import { resolveDshHome } from '../governance.mjs'
import { calculateRequestCost, loadPricingConfig, normalizeProviderKey, sanitizePricingConfig } from '../pricing.mjs'
import { calcXiyoujiBooks, formatAppSourceLabel, formatHourKey, localDateKey, normalizeUsageRange } from './helpers.mjs'
import { loadDshSessionLogsIndex, loadSessionSummaries, normalizeSessionIds } from './indexer.mjs'

export function mergeDshTelemetry(projData, logData, pricingConfig) {
  const projByNormId = new Map()
  for (const r of projData.records) {
    projByNormId.set(normalizeSessionIds(r.id), r)
  }

  const rawById = new Map()
  for (const ls of logData.sessions) {
    const key = normalizeSessionIds(ls.sessionId)
    const projMeta = projByNormId.get(key)
    // Prefer working directory / subagent hint from projcache if session header lacked it
    const project = ls.project && ls.project !== '未分类' ? ls.project : projMeta?.project || '未分类'
    const isSubagent = Boolean(ls.isSubagent || projMeta?.isSubagent)

    if (ls.totalTokens > 0 || (ls.requests && ls.requests.length > 0)) {
      rawById.set(key, {
        ...ls,
        id: key,
        project,
        isSubagent,
        fromRawLog: true,
      })
    }
  }

  const mergedSessions = []
  for (const s of rawById.values()) {
    // Re-attach project & app label on individual requests
    const reqs = Array.isArray(s.requests)
      ? s.requests.map((r) => ({
          ...r,
          proj: s.project,
          app: r.app === 'compaction' ? 'compaction' : s.isSubagent ? 'subagent' : 'main',
        }))
      : []
    mergedSessions.push({
      id: s.id,
      project: s.project,
      isSubagent: s.isSubagent,
      createdAt: s.createdAt,
      lastAt: s.lastAt,
      provider: s.provider,
      model: s.model,
      turns: Math.max(s.steps, 1),
      steps: Math.max(s.steps, reqs.filter((x) => x.sr !== 'retry').length),
      retryCount: s.retryCount || 0,
      uncachedInput: s.uncachedInput,
      output: s.output,
      cacheRead: s.cacheRead,
      cacheWrite: s.cacheWrite,
      totalTokens: s.totalTokens,
      realConsumedTokens: s.uncachedInput + s.output + s.cacheWrite,
      decodeMs: s.decodeMs,
      decodeTokens: s.decodeTokens,
      ttftMs: s.ttftMs,
      ttftSteps: s.ttftSteps,
      tokPerSec: s.tokPerSec,
      ttftSec: s.ttftSec,
      byProviderModel: s.byProviderModel.map((pm) => ({
        provider: pm.prov,
        model: pm.mod,
        input: pm.in,
        output: pm.out,
        cacheRead: pm.cr,
        cacheWrite: pm.cw,
        requests: pm.reqs,
      })),
      dailyBuckets: s.dailyBuckets,
      rawRequests: reqs,
      fromRawLog: true,
    })
  }

  // Add archived projcache-only sessions
  for (const p of projData.records) {
    const key = normalizeSessionIds(p.id)
    if (rawById.has(key)) continue
    const reqs = (p.recentSteps || []).map((st, idx) => ({
      id: `${key}:p:${idx}`,
      at: st.at || p.lastAt,
      sid: key,
      proj: p.project,
      app: st.isSummaryFallback ? 'compaction' : p.isSubagent ? 'subagent' : 'main',
      prov: st.provider,
      mod: st.model,
      in: st.input,
      out: st.output,
      cr: st.cacheRead,
      cw: st.cacheWrite,
      rs: 0,
      st: 200,
      err: '',
      sr: st.isSummaryFallback ? 'summary' : 'stop',
      tps: st.tokPerSec || 0,
      ttft: st.ttftSec || 0,
      dur: 0,
      reportedCost: st.reportedCost || 0,
    }))
    mergedSessions.push({
      ...p,
      rawRequests: reqs,
      fromRawLog: false,
    })
  }

  // Price every session & request under current pricingConfig
  const pricedSessions = []
  for (const s of mergedSessions) {
    const pricedReqs = []
    let reqCostUsdSum = 0
    let reqCostCnySum = 0
    let reqDispSum = 0
    const reqDayCost = {}

    for (const r of s.rawRequests || []) {
      if (r.sr === 'retry') {
        pricedReqs.push({
          ...r,
          source: formatAppSourceLabel(r.app),
          costUsd: 0,
          costCny: 0,
          displayCost: 0,
          cost: 0,
          costEstimated: false,
          tier: 'retry',
          tierLabel: r.st > 0 ? `HTTP ${r.st}` : r.err ? `重试 (${r.err})` : '重试',
          multiplier: 1,
          rateSummary: '重试/未计费',
          breakdown: null,
        })
        continue
      }
      const calc = calculateRequestCost(
        {
          provider: r.prov,
          model: r.mod,
          input: r.in,
          output: r.out,
          cacheRead: r.cr,
          cacheWrite: r.cw,
          atMs: r.at,
        },
        pricingConfig,
      )
      reqCostUsdSum += calc.costUsd
      reqCostCnySum += calc.costCny
      reqDispSum += calc.displayCost
      const dk = localDateKey(r.at || s.lastAt)
      if (dk) {
        if (!reqDayCost[dk]) reqDayCost[dk] = { usd: 0, cny: 0, disp: 0 }
        reqDayCost[dk].usd += calc.costUsd
        reqDayCost[dk].cny += calc.costCny
        reqDayCost[dk].disp += calc.displayCost
      }
      pricedReqs.push({
        ...r,
        source: formatAppSourceLabel(r.app),
        costUsd: Number(calc.costUsd.toFixed(6)),
        costCny: Number(calc.costCny.toFixed(6)),
        displayCost: Number(calc.displayCost.toFixed(6)),
        cost: Number(calc.displayCost.toFixed(6)),
        costEstimated: calc.isEstimated,
        tier: calc.tier,
        tierLabel: calc.tierLabel,
        multiplier: calc.multiplier,
        rateSummary: `${calc.currencySymbol}${calc.rates.input}/${calc.rates.output} (hit ${calc.rates.cacheRead})`,
        breakdown: {
          inputCost: Number(calc.inputCost.toFixed(6)),
          outputCost: Number(calc.outputCost.toFixed(6)),
          cacheReadCost: Number(calc.cacheReadCost.toFixed(6)),
          cacheWriteCost: Number(calc.cacheWriteCost.toFixed(6)),
          cacheSaved: Number(calc.cacheSavedDisplay.toFixed(6)),
          rates: calc.rates,
          multiplier: calc.multiplier,
          peakFactor: calc.peakFactor,
          tierLabel: calc.tierLabel,
        },
      })
    }

    // Recompute per-provider/model aggregates accurately using exact pricingConfig
    let sessionCostUsd = 0
    let sessionCostCny = 0
    let sessionDispCost = 0
    let anyEstimated = false
    const pmPriced = []

    if (s.fromRawLog && pricedReqs.length > 0) {
      // Group pricedReqs for raw log sessions so multi-step peak/offPeak sums match 100%!
      const reqByPm = new Map()
      for (const r of pricedReqs) {
        if (r.sr === 'retry') continue
        const key = `${r.prov}\0${r.mod}`
        const g = reqByPm.get(key) || {
          provider: r.prov,
          model: r.mod,
          requests: 0,
          input: 0,
          output: 0,
          cacheRead: 0,
          cacheWrite: 0,
          costUsd: 0,
          costCny: 0,
          displayCost: 0,
          estimated: false,
        }
        g.requests += 1
        g.input += r.in
        g.output += r.out
        g.cacheRead += r.cr
        g.cacheWrite += r.cw
        g.costUsd += r.costUsd
        g.costCny += r.costCny
        g.displayCost += r.displayCost
        if (r.costEstimated) g.estimated = true
        reqByPm.set(key, g)
      }
      // If session summary has remaining tokens beyond pruned request slice, add remainder cleanly
      let coveredIn = 0
      let coveredOut = 0
      let coveredCr = 0
      let coveredCw = 0
      for (const g of reqByPm.values()) {
        coveredIn += g.input
        coveredOut += g.output
        coveredCr += g.cacheRead
        coveredCw += g.cacheWrite
      }
      if (s.totalTokens > coveredIn + coveredOut + coveredCr + coveredCw) {
        for (const pm of s.byProviderModel) {
          const calc = calculateRequestCost(
            {
              provider: pm.provider,
              model: pm.model,
              input: pm.input,
              output: pm.output,
              cacheRead: pm.cacheRead,
              cacheWrite: pm.cacheWrite,
              atMs: s.lastAt,
            },
            pricingConfig,
          )
          if (calc.isEstimated) anyEstimated = true
          sessionCostUsd += calc.costUsd
          sessionCostCny += calc.costCny
          sessionDispCost += calc.displayCost
          pmPriced.push({ ...pm, costUsd: calc.costUsd, costCny: calc.costCny, displayCost: calc.displayCost, cost: calc.displayCost, costEstimated: calc.isEstimated })
        }
      } else {
        for (const g of reqByPm.values()) {
          if (g.estimated) anyEstimated = true
          sessionCostUsd += g.costUsd
          sessionCostCny += g.costCny
          sessionDispCost += g.displayCost
          pmPriced.push({ ...g, cost: g.displayCost, costEstimated: g.estimated })
        }
      }
    } else {
      for (const pm of s.byProviderModel) {
        const calc = calculateRequestCost(
          {
            provider: pm.provider,
            model: pm.model,
            input: pm.input,
            output: pm.output,
            cacheRead: pm.cacheRead,
            cacheWrite: pm.cacheWrite,
            atMs: s.lastAt,
          },
          pricingConfig,
        )
        if (calc.isEstimated) anyEstimated = true
        sessionCostUsd += calc.costUsd
        sessionCostCny += calc.costCny
        sessionDispCost += calc.displayCost
        pmPriced.push({ ...pm, costUsd: calc.costUsd, costCny: calc.costCny, displayCost: calc.displayCost, cost: calc.displayCost, costEstimated: calc.isEstimated })
      }
    }

    // Reconcile daily bucket costs cleanly
    const dailyOut = {}
    let totalBucketTok = 0
    for (const d of Object.values(s.dailyBuckets || {})) totalBucketTok += d.tokens || 0
    for (const [dk, d] of Object.entries(s.dailyBuckets || {})) {
      const exact = reqDayCost[dk]
      const ratio = totalBucketTok > 0 ? (d.tokens || 0) / totalBucketTok : 1
      dailyOut[dk] = {
        ...d,
        costUsd: exact && exact.usd > 0 ? exact.usd : sessionCostUsd * ratio,
        costCny: exact && exact.cny > 0 ? exact.cny : sessionCostCny * ratio,
        cost: exact && exact.disp > 0 ? exact.disp : sessionDispCost * ratio,
      }
    }

    pricedSessions.push({
      ...s,
      byProviderModel: pmPriced,
      totalCostUsd: sessionCostUsd,
      totalCostCny: sessionCostCny,
      totalCost: sessionDispCost,
      hasEstimatedCost: anyEstimated,
      dailyBuckets: dailyOut,
      pricedRequests: pricedReqs,
    })
  }

  return pricedSessions
}

export function buildHeatmap(dailyAllMap, nowMs) {
  const days = 182
  const today = new Date(nowMs)
  today.setHours(0, 0, 0, 0)
  const endMs = today.getTime()
  const cells = []
  let maxTokens = 0

  for (let i = days - 1; i >= 0; i -= 1) {
    const d = new Date(endMs - i * 86_400_000)
    const key = localDateKey(d.getTime())
    const bucket = dailyAllMap.get(key)
    const tokens = bucket ? bucket.tokens : 0
    const requests = bucket ? bucket.requests : 0
    const cost = bucket ? Number((bucket.cost || 0).toFixed(4)) : 0
    const input = bucket ? bucket.input || 0 : 0
    const output = bucket ? bucket.output || 0 : 0
    const cacheRead = bucket ? bucket.cacheRead || 0 : 0
    const cacheWrite = bucket ? bucket.cacheWrite || 0 : 0
    if (tokens > maxTokens) maxTokens = tokens
    cells.push({
      date: key,
      month: d.getMonth() + 1,
      day: d.getDate(),
      dow: d.getDay(),
      label: `${d.getMonth() + 1}月${d.getDate()}日`,
      tokens,
      requests,
      cost,
      input,
      output,
      cacheRead,
      cacheWrite,
      level: 0,
    })
  }

  for (const c of cells) {
    if (c.tokens <= 0 || maxTokens <= 0) {
      c.level = 0
    } else {
      const ratio = c.tokens / maxTokens
      if (ratio >= 0.72) c.level = 4
      else if (ratio >= 0.42) c.level = 3
      else if (ratio >= 0.16) c.level = 2
      else c.level = 1
    }
  }

  return cells
}

export function buildHourlySeries(sessions, cutoffMs, nowMs) {
  const endHour = new Date(nowMs)
  endHour.setMinutes(0, 0, 0)
  const endHourMs = endHour.getTime()
  const startHourMs = endHourMs - 23 * 3_600_000
  const buckets = new Map()
  const ordered = []

  for (let i = 0; i < 24; i += 1) {
    const ms = startHourMs + i * 3_600_000
    const key = formatHourKey(ms)
    const d = new Date(ms)
    const hh = String(d.getHours()).padStart(2, '0')
    const item = {
      key,
      label: `${hh}:00`,
      cost: 0,
      costUsd: 0,
      costCny: 0,
      requests: 0,
      tokens: 0,
      realConsumedTokens: 0,
      uncachedInput: 0,
      input: 0,
      output: 0,
      cacheRead: 0,
      cacheWrite: 0,
      cacheHitRate: 0,
    }
    buckets.set(key, item)
    ordered.push(item)
  }

  const effectiveStart = Math.max(startHourMs, cutoffMs || 0)
  for (const s of sessions) {
    const reqs = Array.isArray(s.pricedRequests) ? s.pricedRequests : []
    if (reqs.length > 0 && s.fromRawLog) {
      for (const st of reqs) {
        if (st.sr === 'retry' || st.at < effectiveStart || st.at > nowMs + 60_000) continue
        const b = buckets.get(formatHourKey(st.at))
        if (!b) continue
        b.cost += st.displayCost
        b.costUsd += st.costUsd
        b.costCny += st.costCny
        b.requests += 1
        b.tokens += st.in + st.out + st.cr + st.cw
        b.realConsumedTokens += st.in + st.out + st.cw
        b.uncachedInput += st.in
        b.input += st.in
        b.output += st.out
        b.cacheRead += st.cr
        b.cacheWrite += st.cw
      }
    } else if (reqs.length > 0 && !s.fromRawLog) {
      for (const st of reqs) {
        if (st.at < effectiveStart || st.at > nowMs + 60_000) continue
        const b = buckets.get(formatHourKey(st.at))
        if (!b) continue
        b.cost += st.displayCost
        b.costUsd += st.costUsd
        b.costCny += st.costCny
        b.requests += st.sr === 'summary' ? Math.max(1, s.steps) : 1
        b.tokens += st.in + st.out + st.cr + st.cw
        b.realConsumedTokens += st.in + st.out + st.cw
        b.uncachedInput += st.in
        b.input += st.in
        b.output += st.out
        b.cacheRead += st.cr
        b.cacheWrite += st.cw
      }
    } else if (s.lastAt >= effectiveStart && s.totalTokens > 0) {
      const b = buckets.get(formatHourKey(s.lastAt))
      if (b) {
        b.cost += s.totalCost
        b.costUsd += s.totalCostUsd
        b.costCny += s.totalCostCny
        b.requests += s.steps
        b.tokens += s.totalTokens
        b.realConsumedTokens += s.realConsumedTokens
        b.uncachedInput += s.uncachedInput
        b.input += s.uncachedInput
        b.output += s.output
        b.cacheRead += s.cacheRead
        b.cacheWrite += s.cacheWrite
      }
    }
  }

  for (const b of ordered) {
    const denom = b.uncachedInput + b.cacheRead
    b.cacheHitRate = denom > 0 ? Number(((b.cacheRead / denom) * 100).toFixed(1)) : 0
    b.cost = Number(b.cost.toFixed(4))
    b.costUsd = Number(b.costUsd.toFixed(4))
    b.costCny = Number(b.costCny.toFixed(4))
  }
  return ordered
}

export function mapPublicRequestRow(r) {
  return {
    id: r.id,
    at: r.at,
    sessionId: r.sid,
    project: r.proj,
    source: r.source,
    appKind: r.app,
    provider: r.prov,
    model: r.mod,
    statusCode: r.st,
    stopReason: r.sr,
    errorCode: r.err,
    cost: Number((r.displayCost || 0).toFixed(4)),
    costUsd: Number((r.costUsd || 0).toFixed(4)),
    costCny: Number((r.costCny || 0).toFixed(4)),
    costEstimated: Boolean(r.costEstimated),
    tier: r.tier,
    tierLabel: r.tierLabel,
    multiplier: r.multiplier,
    rateSummary: r.rateSummary,
    breakdown: r.breakdown,
    input: r.in,
    output: r.out,
    cacheRead: r.cr,
    cacheWrite: r.cw,
    reasoningTokens: r.rs || 0,
    tokPerSec: r.tps || 0,
    ttftSec: r.ttft || 0,
    durationSec: r.dur || 0,
  }
}

export function collectUsageStats(options = {}) {
  const dshHome = resolveDshHome(options.dshHome)
  const range = normalizeUsageRange(options.range || 'all')
  const projectFilter = String(options.project || '').trim()
  const limitLogs = Math.min(500, Math.max(10, Number(options.limitLogs || 200) || 200))
  const nowMs = Number.isFinite(Number(options.nowMs)) ? Number(options.nowMs) : Date.now()
  const pricingConfig = options.pricingConfig ? sanitizePricingConfig(options.pricingConfig) : loadPricingConfig(dshHome)

  const projData = loadSessionSummaries(dshHome, { forceRefresh: Boolean(options.forceRefresh) })
  const logData = loadDshSessionLogsIndex(dshHome, { forceRefresh: Boolean(options.forceRefresh) })
  const records = mergeDshTelemetry(projData, logData, pricingConfig)

  const projectCounts = new Map()
  for (const r of records) {
    projectCounts.set(r.project, (projectCounts.get(r.project) || 0) + 1)
  }
  const projects = Array.from(projectCounts.entries())
    .sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))
    .map(([name, count]) => ({ name, count }))

  const projectRecords = projectFilter ? records.filter((r) => r.project === projectFilter) : records

  let cutoffMs = 0
  if (range === '24h') cutoffMs = nowMs - 24 * 3_600_000
  else if (range === '7d') cutoffMs = nowMs - 7 * 86_400_000
  else if (range === '30d') cutoffMs = nowMs - 30 * 86_400_000

  const filtered = cutoffMs > 0 ? projectRecords.filter((r) => r.lastAt >= cutoffMs) : projectRecords

  let sessionCount = 0
  let mainSessions = 0
  let subagentSessions = 0
  let messages = 0
  let totalRequests = 0
  let totalTokens = 0
  let mainTokens = 0
  let subagentTokens = 0
  let uncachedInput = 0
  let outputTokens = 0
  let cacheReadTokens = 0
  let cacheWriteTokens = 0
  let realConsumedTokens = 0
  let totalCostUsd = 0
  let totalCostCny = 0
  let displayTotalCost = 0
  let requestOkCount = 0
  let requestErrorCount = 0

  const activeDaySet = new Set()
  const dailyFilteredMap = new Map()
  const dailyHeatmapMap = new Map()
  const providerAgg = new Map()
  const modelAgg = new Map()
  const allRequestRows = []

  const cutoffDayKey = cutoffMs > 0 ? localDateKey(cutoffMs) : ''
  const heatmapSource = range === 'all' ? projectRecords : filtered
  for (const s of heatmapSource) {
    for (const [dayKey, d] of Object.entries(s.dailyBuckets || {})) {
      if (cutoffDayKey && dayKey < cutoffDayKey) continue
      const prev = dailyHeatmapMap.get(dayKey) || {
        tokens: 0,
        requests: 0,
        cost: 0,
        input: 0,
        output: 0,
        cacheRead: 0,
        cacheWrite: 0,
      }
      prev.tokens += d.tokens || 0
      prev.requests += d.requests || 0
      prev.cost += d.cost || 0
      prev.input += d.input || 0
      prev.output += d.output || 0
      prev.cacheRead += d.cacheRead || 0
      prev.cacheWrite += d.cacheWrite || 0
      dailyHeatmapMap.set(dayKey, prev)
    }
  }

  for (const s of filtered) {
    sessionCount += 1
    if (s.isSubagent) subagentSessions += 1
    else mainSessions += 1

    messages += s.steps || s.turns || 0
    totalRequests += s.steps || s.turns || 0
    totalTokens += s.totalTokens || 0
    if (s.isSubagent) subagentTokens += s.totalTokens || 0
    else mainTokens += s.totalTokens || 0

    uncachedInput += s.uncachedInput || 0
    outputTokens += s.output || 0
    cacheReadTokens += s.cacheRead || 0
    cacheWriteTokens += s.cacheWrite || 0
    realConsumedTokens += s.realConsumedTokens || 0
    totalCostUsd += s.totalCostUsd || 0
    totalCostCny += s.totalCostCny || 0
    displayTotalCost += s.totalCost || 0

    for (const [dayKey, d] of Object.entries(s.dailyBuckets || {})) {
      if (cutoffDayKey && dayKey < cutoffDayKey) continue
      if ((d.tokens || 0) > 0 || (d.requests || 0) > 0) {
        activeDaySet.add(dayKey)
        const df = dailyFilteredMap.get(dayKey) || {
          date: dayKey,
          cost: 0,
          costUsd: 0,
          costCny: 0,
          requests: 0,
          tokens: 0,
          realConsumedTokens: 0,
          uncachedInput: 0,
          output: 0,
          cacheRead: 0,
          cacheWrite: 0,
        }
        df.cost += d.cost || 0
        df.costUsd += d.costUsd || 0
        df.costCny += d.costCny || 0
        df.requests += d.requests || 0
        df.tokens += d.tokens || 0
        df.uncachedInput += d.input || 0
        df.output += d.output || 0
        df.cacheRead += d.cacheRead || 0
        df.cacheWrite += d.cacheWrite || 0
        df.realConsumedTokens += (d.input || 0) + (d.output || 0) + (d.cacheWrite || 0)
        dailyFilteredMap.set(dayKey, df)
      }
    }

    const sessionTotalPMTokens = s.byProviderModel.reduce((acc, x) => acc + x.input + x.output + x.cacheRead + x.cacheWrite, 0)
    for (const pm of s.byProviderModel) {
      const pmTokens = pm.input + pm.output + pm.cacheRead + pm.cacheWrite
      const shareRatio = sessionTotalPMTokens > 0 ? pmTokens / sessionTotalPMTokens : 1
      const estReqs = pm.requests || Math.max(1, Math.round((s.steps || 1) * shareRatio))

      if (!providerAgg.has(pm.provider)) {
        providerAgg.set(pm.provider, {
          provider: pm.provider,
          requests: 0,
          input: 0,
          output: 0,
          cacheRead: 0,
          cacheWrite: 0,
          totalTokens: 0,
          realConsumedTokens: 0,
          cost: 0,
          costUsd: 0,
          costCny: 0,
          decodeMs: 0,
          decodeTokens: 0,
          ttftMs: 0,
          ttftSteps: 0,
        })
      }
      const pEntry = providerAgg.get(pm.provider)
      pEntry.requests += estReqs
      pEntry.input += pm.input
      pEntry.output += pm.output
      pEntry.cacheRead += pm.cacheRead
      pEntry.cacheWrite += pm.cacheWrite
      pEntry.totalTokens += pmTokens
      pEntry.realConsumedTokens += pm.input + pm.output + pm.cacheWrite
      pEntry.cost += pm.displayCost || pm.cost || 0
      pEntry.costUsd += pm.costUsd || 0
      pEntry.costCny += pm.costCny || 0
      pEntry.decodeMs += (s.decodeMs || 0) * shareRatio
      pEntry.decodeTokens += (s.decodeTokens || 0) * shareRatio
      pEntry.ttftMs += (s.ttftMs || 0) * shareRatio
      pEntry.ttftSteps += (s.ttftSteps || 0) * shareRatio

      if (!modelAgg.has(pm.model)) {
        modelAgg.set(pm.model, {
          model: pm.model,
          provider: pm.provider,
          requests: 0,
          input: 0,
          output: 0,
          cacheRead: 0,
          cacheWrite: 0,
          totalTokens: 0,
          realConsumedTokens: 0,
          cost: 0,
          costUsd: 0,
          costCny: 0,
          decodeMs: 0,
          decodeTokens: 0,
          ttftMs: 0,
          ttftSteps: 0,
        })
      }
      const mEntry = modelAgg.get(pm.model)
      mEntry.requests += estReqs
      mEntry.input += pm.input
      mEntry.output += pm.output
      mEntry.cacheRead += pm.cacheRead
      mEntry.cacheWrite += pm.cacheWrite
      mEntry.totalTokens += pmTokens
      mEntry.realConsumedTokens += pm.input + pm.output + pm.cacheWrite
      mEntry.cost += pm.displayCost || pm.cost || 0
      mEntry.costUsd += pm.costUsd || 0
      mEntry.costCny += pm.costCny || 0
      mEntry.decodeMs += (s.decodeMs || 0) * shareRatio
      mEntry.decodeTokens += (s.decodeTokens || 0) * shareRatio
      mEntry.ttftMs += (s.ttftMs || 0) * shareRatio
      mEntry.ttftSteps += (s.ttftSteps || 0) * shareRatio
    }

    for (const st of s.pricedRequests || []) {
      if (cutoffMs > 0 && st.at > 0 && st.at < cutoffMs) continue
      if (st.sr === 'retry' || st.st >= 400 || st.st === 0) requestErrorCount += 1
      else requestOkCount += 1
      allRequestRows.push(st)
    }
  }

  allRequestRows.sort((a, b) => b.at - a.at)
  const recentRequests = allRequestRows.slice(0, limitLogs).map(mapPublicRequestRow)

  const finalizeGroup = (items, includeModel) =>
    items
      .map((g) => {
        const denom = g.input + g.cacheRead
        const multKey = normalizeProviderKey(g.provider)
        const base = {
          provider: g.provider,
          multiplier: Object.hasOwn(pricingConfig.providerMultipliers, multKey) ? pricingConfig.providerMultipliers[multKey] : 1,
          requests: g.requests,
          input: g.input,
          output: g.output,
          cacheRead: g.cacheRead,
          cacheWrite: g.cacheWrite,
          totalTokens: g.totalTokens,
          realConsumedTokens: g.realConsumedTokens,
          sharePct: totalTokens > 0 ? Number(((g.totalTokens / totalTokens) * 100).toFixed(1)) : 0,
          cost: Number(g.cost.toFixed(4)),
          costUsd: Number(g.costUsd.toFixed(4)),
          costCny: Number(g.costCny.toFixed(4)),
          cacheHitRate: denom > 0 ? Number(((g.cacheRead / denom) * 100).toFixed(1)) : 0,
          avgTokPerSec: g.decodeMs > 0 && g.decodeTokens > 0 ? Number(((g.decodeTokens * 1000) / g.decodeMs).toFixed(1)) : 0,
          avgTtftSec: g.ttftSteps > 0 && g.ttftMs > 0 ? Number((g.ttftMs / g.ttftSteps / 1000).toFixed(2)) : 0,
        }
        return includeModel ? { model: g.model, ...base } : base
      })
      .sort((a, b) => b.totalTokens - a.totalTokens || b.requests - a.requests)

  const providers = finalizeGroup(Array.from(providerAgg.values()), false)
  const models = finalizeGroup(Array.from(modelAgg.values()), true)
  const topModel = models[0] ? models[0].model : '—'

  const cacheDenom = uncachedInput + cacheReadTokens
  const cacheHitRate = cacheDenom > 0 ? Number(((cacheReadTokens / cacheDenom) * 100).toFixed(1)) : 0
  const mainPct = totalTokens > 0 ? Math.round((mainTokens / totalTokens) * 100) : 100
  const subagentPct = totalTokens > 0 ? Math.max(0, 100 - mainPct) : 0

  const dailySeries = Array.from(dailyFilteredMap.values())
    .sort((a, b) => a.date.localeCompare(b.date))
    .slice(-30)
    .map((d) => {
      const denom = d.uncachedInput + d.cacheRead
      return {
        key: d.date,
        label: d.date.slice(5),
        cost: Number(d.cost.toFixed(4)),
        costUsd: Number(d.costUsd.toFixed(4)),
        costCny: Number(d.costCny.toFixed(4)),
        requests: d.requests,
        tokens: d.tokens,
        realConsumedTokens: d.realConsumedTokens,
        input: d.uncachedInput,
        output: d.output,
        cacheRead: d.cacheRead,
        cacheWrite: d.cacheWrite,
        cacheHitRate: denom > 0 ? Number(((d.cacheRead / denom) * 100).toFixed(1)) : 0,
      }
    })

  const currency = pricingConfig.currency
  const currencySymbol = currency === 'CNY' ? '¥' : '$'

  return {
    ok: true,
    scope: 'dsh-only',
    generatedAt: new Date(nowMs).toISOString(),
    range,
    project: projectFilter,
    projects,
    pricing: pricingConfig,
    currency,
    currencySymbol,
    cacheStats: {
      scannedFiles: projData.scannedFiles + logData.scannedLogFiles,
      scannedProjFiles: projData.scannedFiles,
      scannedLogFiles: logData.scannedLogFiles,
      cacheHits: projData.cacheHits + logData.cacheHits,
      reparsed: projData.reparsed + logData.reparsed,
      totalSessionsIndexed: records.length,
      excludedImportedSessions: projData.excludedImported + logData.excludedImported,
    },
    overview: {
      sessions: sessionCount,
      mainSessions,
      subagentSessions,
      messages,
      totalTokens,
      mainPct,
      subagentPct,
      activeDays: activeDaySet.size,
      cacheHitRate,
      topModel,
      xiyoujiBooks: calcXiyoujiBooks(totalTokens),
      uncachedInput,
      outputTokens,
      cacheReadTokens,
      cacheWriteTokens,
    },
    costSummary: {
      currency,
      currencySymbol,
      usdToCnyRate: pricingConfig.usdToCnyRate,
      peakPricingEnabled: pricingConfig.peakPricingEnabled,
      displayTotalCost: Number(displayTotalCost.toFixed(4)),
      totalCostUsd: Number(totalCostUsd.toFixed(4)),
      totalCostCny: Number(totalCostCny.toFixed(4)),
      costMode: pricingConfig.peakPricingEnabled ? 'peak-aware' : 'flat',
      totalRequests,
      realConsumedTokens,
      cacheHitRate,
    },
    requestLogStats: {
      total: allRequestRows.length,
      okCount: requestOkCount,
      errorCount: requestErrorCount,
      excludedImportedSessions: projData.excludedImported + logData.excludedImported,
    },
    requestLogTotal: allRequestRows.length,
    heatmap: buildHeatmap(dailyHeatmapMap, nowMs),
    hourlySeries: buildHourlySeries(filtered, cutoffMs, nowMs),
    dailySeries,
    recentRequests,
    providers,
    models,
  }
}

export function queryUsageRequests(options = {}) {
  const dshHome = resolveDshHome(options.dshHome)
  const range = normalizeUsageRange(options.range || 'all')
  const projectFilter = String(options.project || '').trim()
  const providerFilter = String(options.provider || '').trim().toLowerCase()
  const modelFilter = String(options.model || '').trim().toLowerCase()
  const statusFilter = String(options.status || 'all').trim().toLowerCase()
  const search = String(options.search || '').trim().toLowerCase()
  const page = Math.max(1, Number(options.page) || 1)
  const pageSize = Math.min(200, Math.max(5, Number(options.pageSize) || 25))
  const nowMs = Number.isFinite(Number(options.nowMs)) ? Number(options.nowMs) : Date.now()

  const pricingConfig = options.pricingConfig ? sanitizePricingConfig(options.pricingConfig) : loadPricingConfig(dshHome)
  const projData = loadSessionSummaries(dshHome, { forceRefresh: Boolean(options.forceRefresh) })
  const logData = loadDshSessionLogsIndex(dshHome, { forceRefresh: Boolean(options.forceRefresh) })
  const records = mergeDshTelemetry(projData, logData, pricingConfig)

  let cutoffMs = 0
  if (range === '24h') cutoffMs = nowMs - 24 * 3_600_000
  else if (range === '7d') cutoffMs = nowMs - 7 * 86_400_000
  else if (range === '30d') cutoffMs = nowMs - 30 * 86_400_000

  const rows = []
  const providerSet = new Set()
  const modelSet = new Set()
  let okCount = 0
  let errorCount = 0

  for (const s of records) {
    if (projectFilter && s.project !== projectFilter) continue
    if (cutoffMs > 0 && s.lastAt < cutoffMs) continue
    for (const r of s.pricedRequests || []) {
      if (cutoffMs > 0 && r.at > 0 && r.at < cutoffMs) continue
      providerSet.add(r.prov)
      modelSet.add(r.mod)
      const isErr = r.sr === 'retry' || r.st >= 400 || r.st === 0
      if (isErr) errorCount += 1
      else okCount += 1

      if (providerFilter && r.prov.toLowerCase() !== providerFilter) continue
      if (modelFilter && r.mod.toLowerCase() !== modelFilter) continue
      if (statusFilter === 'ok' && isErr) continue
      if (statusFilter === 'error' && !isErr) continue
      if (search) {
        const hay = `${r.mod} ${r.prov} ${r.proj} ${r.err || ''} ${r.sr || ''}`.toLowerCase()
        if (!hay.includes(search)) continue
      }
      rows.push(r)
    }
  }

  rows.sort((a, b) => b.at - a.at)
  const total = rows.length
  const totalPages = Math.max(1, Math.ceil(total / pageSize))
  const safePage = Math.min(page, totalPages)
  const start = (safePage - 1) * pageSize
  const items = rows.slice(start, start + pageSize).map(mapPublicRequestRow)

  return {
    ok: true,
    scope: 'dsh-only',
    currency: pricingConfig.currency,
    currencySymbol: pricingConfig.currency === 'CNY' ? '¥' : '$',
    total,
    okCount,
    errorCount,
    page: safePage,
    pageSize,
    totalPages,
    providers: Array.from(providerSet).sort(),
    models: Array.from(modelSet).sort(),
    items,
  }
}

export function fmtCompact(n) {
  const v = Number(n) || 0
  if (v >= 1_000_000_000) return `${(v / 1_000_000_000).toFixed(2)}B`
  if (v >= 1_000_000) return `${(v / 1_000_000).toFixed(1)}M`
  if (v >= 1_000) return `${(v / 1_000).toFixed(1)}K`
  return String(Math.round(v))
}

export function formatUsageText(report) {
  if (!report || !report.ok) return '未能读取本机 DSH 用量统计。'
  const o = report.overview
  const c = report.costSummary
  const sym = c.currencySymbol || '$'
  const costVal = c.displayTotalCost !== undefined ? c.displayTotalCost : c.totalCostUsd
  const lines = [
    `DSH 专属本机用量统计（范围: ${report.range}${report.project ? ` · 项目: ${report.project}` : ' · 全部项目'}）`,
    `会话数: ${o.sessions}（主会话 ${o.mainSessions} / 子代理 ${o.subagentSessions}） · 消息/步数: ${o.messages.toLocaleString('en-US')}`,
    `Token 总量: ${fmtCompact(o.totalTokens)}（主会话 ${o.mainPct}% · 子代理 ${o.subagentPct}%） · 缓存命中率: ${o.cacheHitRate}%`,
    `活跃天数: ${o.activeDays} 天 · 最常用模型: ${o.topModel} · 约合 ${o.xiyoujiBooks.toLocaleString('en-US')} 本《西游记》`,
    `总成本(${c.currency || 'USD'} · ${c.peakPricingEnabled ? '含峰谷计价' : '平价'}): ${sym}${Number(costVal || 0).toFixed(2)}（≈$${c.totalCostUsd.toFixed(2)} / ¥${(c.totalCostCny || c.totalCostUsd * 7.2).toFixed(2)}） · 总请求: ${c.totalRequests} · 日志明细: ${report.requestLogTotal || 0} 条`,
  ]
  if (report.models.length > 0) {
    lines.push('主要模型 Top 5:')
    for (const m of report.models.slice(0, 5)) {
      lines.push(`  - ${m.model} (${m.provider}): ${fmtCompact(m.totalTokens)} tok (${m.sharePct}%), ${sym}${Number(m.cost || 0).toFixed(2)}, 命中 ${m.cacheHitRate}%, 均速 ${m.avgTokPerSec} tok/s`)
    }
  }
  return lines.join('\n')
}
