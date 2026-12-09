import { IMPORTED_SOURCE_RE, MAX_RECENT_STEPS_PER_SESSION, localDateKey, sanitizeIdentifier, sanitizeProjectName, toSafeNum, unwrapProvider } from './helpers.mjs'

export function parseFpStep(entry, defaultSpeed, defaultTtft) {
  if (!entry || typeof entry !== 'object') return null
  const at = toSafeNum(entry.at)
  let fp = []
  if (typeof entry.fp === 'string' && entry.fp.startsWith('[')) {
    try {
      const parsed = JSON.parse(entry.fp)
      if (Array.isArray(parsed)) fp = parsed
    } catch {
      return null
    }
  } else if (Array.isArray(entry.fp)) {
    fp = entry.fp
  }
  const provider = unwrapProvider(sanitizeIdentifier(fp[0], 'unknown'))
  const model = sanitizeIdentifier(fp[1], 'unknown')
  const input = toSafeNum(fp[2])
  const output = toSafeNum(fp[3])
  const cacheRead = toSafeNum(fp[4])
  const cacheWrite = toSafeNum(fp[5])
  const reportedCost = toSafeNum(entry.cost)
  return {
    at,
    provider,
    model,
    input,
    output,
    cacheRead,
    cacheWrite,
    reportedCost,
    tokPerSec: defaultSpeed,
    ttftSec: defaultTtft,
  }
}

export function parseSessionProjectionRecord(sessionId, parsedJson, statInfo = {}) {
  const rows = parsedJson && parsedJson.record && parsedJson.record.rows ? parsedJson.record.rows : {}
  const fallbackAt = toSafeNum(statInfo.mtimeMs) || Date.now()

  const importMetaVal = rows.importMeta && rows.importMeta.val
  const importedVal = rows.imported && rows.imported.val
  const idVal = rows.identity && rows.identity.val ? rows.identity.val : {}
  const listMetaVal = rows.sessionListMetadata && rows.sessionListMetadata.val ? rows.sessionListMetadata.val : {}
  const isImported = Boolean(
    importMetaVal ||
      importedVal ||
      idVal.imported === true ||
      idVal.importedFrom ||
      listMetaVal.importedFrom ||
      (typeof idVal.source === 'string' && IMPORTED_SOURCE_RE.test(idVal.source)),
  )

  const workDirVal = rows.workingDirectory && rows.workingDirectory.val ? rows.workingDirectory.val : ''
  const project = sanitizeProjectName(workDirVal)

  const subVal = rows.subagent && rows.subagent.val
  const isSubagent = Boolean(subVal && typeof subVal === 'object' && (subVal.identity || Object.keys(subVal).length > 0))

  const idCreated = toSafeNum(idVal.createdAt)
  const lastPromptAt = toSafeNum(listMetaVal.lastPromptAt)

  const modelSel = rows.modelSelection && rows.modelSelection.val && rows.modelSelection.val.lastUsed ? rows.modelSelection.val.lastUsed : {}
  const defaultProvider = unwrapProvider(sanitizeIdentifier(modelSel.provider, 'unknown'))
  const defaultModel = sanitizeIdentifier(modelSel.model, 'unknown')

  const stats = rows.sessionStats && rows.sessionStats.val ? rows.sessionStats.val : {}
  const turns = toSafeNum(stats.turns)
  const steps = toSafeNum(stats.steps)
  const decodeMs = toSafeNum(stats.decodeMs)
  const decodeTokens = toSafeNum(stats.decodeTokens)
  const ttftMs = toSafeNum(stats.ttftMs)
  const ttftSteps = toSafeNum(stats.ttftSteps)
  const avgTokPerSec = decodeMs > 0 && decodeTokens > 0 ? Number(((decodeTokens * 1000) / decodeMs).toFixed(1)) : 0
  const avgTtftSec = ttftSteps > 0 && ttftMs > 0 ? Number((ttftMs / ttftSteps / 1000).toFixed(2)) : 0

  const tokTotals = rows.tokenUsage && rows.tokenUsage.val && rows.tokenUsage.val.totals ? rows.tokenUsage.val.totals : {}
  const costVal = rows.costUsage && rows.costUsage.val ? rows.costUsage.val : {}
  const costTotals = costVal.totals && typeof costVal.totals === 'object' ? costVal.totals : {}

  const uncachedInput = toSafeNum(tokTotals.uncachedInputTokens) || toSafeNum(costTotals.input)
  const output = toSafeNum(tokTotals.outputTokens) || toSafeNum(costTotals.output)
  const cacheRead = toSafeNum(tokTotals.cacheReadTokens) || toSafeNum(costTotals.cacheRead)
  const cacheWrite = toSafeNum(tokTotals.cacheWriteTokens) || toSafeNum(costTotals.cacheWrite)
  const totalTokens = uncachedInput + output + cacheRead + cacheWrite
  const realConsumedTokens = uncachedInput + output + cacheWrite

  const rawRecent = Array.isArray(costVal.recent) ? costVal.recent : []
  const recentSteps = []
  let recentTokensSum = 0
  let earliestRecentAt = 0
  let latestRecentAt = 0
  for (const item of rawRecent.slice(-MAX_RECENT_STEPS_PER_SESSION)) {
    const step = parseFpStep(item, avgTokPerSec, avgTtftSec)
    if (!step) continue
    recentSteps.push(step)
    recentTokensSum += step.input + step.output + step.cacheRead + step.cacheWrite
    if (step.at > 0) {
      if (earliestRecentAt === 0 || step.at < earliestRecentAt) earliestRecentAt = step.at
      if (step.at > latestRecentAt) latestRecentAt = step.at
    }
  }

  const lastAt = Math.max(lastPromptAt, latestRecentAt, idCreated, fallbackAt)
  const createdAt = idCreated > 0 ? idCreated : earliestRecentAt > 0 ? earliestRecentAt : lastPromptAt > 0 ? lastPromptAt : fallbackAt

  const byPmRaw = costVal.byProviderModel && typeof costVal.byProviderModel === 'object' ? costVal.byProviderModel : null
  const byProviderModel = []

  if (byPmRaw && Object.keys(byPmRaw).length > 0) {
    for (const [k, v] of Object.entries(byPmRaw)) {
      if (!v || typeof v !== 'object') continue
      const colonIdx = k.indexOf(':')
      const provider = unwrapProvider(sanitizeIdentifier(colonIdx > 0 ? k.slice(0, colonIdx) : defaultProvider, 'unknown'))
      const model = sanitizeIdentifier(colonIdx > 0 ? k.slice(colonIdx + 1) : k || defaultModel, 'unknown')
      const inp = toSafeNum(v.input)
      const out = toSafeNum(v.output)
      const cr = toSafeNum(v.cacheRead)
      const cw = toSafeNum(v.cacheWrite)
      byProviderModel.push({
        provider,
        model,
        input: inp,
        output: out,
        cacheRead: cr,
        cacheWrite: cw,
        reportedCost: toSafeNum(v.cost),
      })
    }
  } else if (totalTokens > 0 || defaultModel !== 'unknown') {
    byProviderModel.push({
      provider: defaultProvider,
      model: defaultModel,
      input: uncachedInput,
      output,
      cacheRead,
      cacheWrite,
      reportedCost: toSafeNum(costTotals.cost),
    })
  }

  // Reconcile any tokenUsage gap without losing token parity.
  let pmInpSum = 0
  let pmOutSum = 0
  let pmCrSum = 0
  let pmCwSum = 0
  for (const pm of byProviderModel) {
    pmInpSum += pm.input
    pmOutSum += pm.output
    pmCrSum += pm.cacheRead
    pmCwSum += pm.cacheWrite
  }
  const gapInp = Math.max(0, uncachedInput - pmInpSum)
  const gapOut = Math.max(0, output - pmOutSum)
  const gapCr = Math.max(0, cacheRead - pmCrSum)
  const gapCw = Math.max(0, cacheWrite - pmCwSum)
  if (gapInp + gapOut + gapCr + gapCw > 0) {
    const targetPm =
      byProviderModel.find((x) => x.provider === defaultProvider && x.model === defaultModel) || byProviderModel[0]
    if (targetPm) {
      targetPm.input += gapInp
      targetPm.output += gapOut
      targetPm.cacheRead += gapCr
      targetPm.cacheWrite += gapCw
    } else {
      byProviderModel.push({
        provider: defaultProvider,
        model: defaultModel,
        input: gapInp,
        output: gapOut,
        cacheRead: gapCr,
        cacheWrite: gapCw,
        reportedCost: 0,
      })
    }
  }

  // Build synthetic summary step when archived projcache has tokens but zero recent steps.
  const effectiveRecentSteps =
    recentSteps.length > 0
      ? recentSteps
      : totalTokens > 0
        ? [
            {
              at: lastAt,
              provider: byProviderModel[0]?.provider || defaultProvider,
              model: byProviderModel[0]?.model || defaultModel,
              input: uncachedInput,
              output,
              cacheRead,
              cacheWrite,
              reportedCost: toSafeNum(costTotals.cost),
              tokPerSec: avgTokPerSec,
              ttftSec: avgTtftSec,
              isSummaryFallback: true,
            },
          ]
        : []

  const dailyBuckets = {}
  const addDaily = (key, tokens, reqs, inp, out, cr, cw) => {
    if (!key) return
    if (!dailyBuckets[key]) {
      dailyBuckets[key] = { tokens: 0, requests: 0, input: 0, output: 0, cacheRead: 0, cacheWrite: 0 }
    }
    dailyBuckets[key].tokens += tokens
    dailyBuckets[key].requests += reqs
    dailyBuckets[key].input += inp
    dailyBuckets[key].output += out
    dailyBuckets[key].cacheRead += cr
    dailyBuckets[key].cacheWrite += cw
  }

  let recentInpSum = 0
  let recentOutSum = 0
  let recentCrSum = 0
  let recentCwSum = 0
  const reqTotal = Math.max(steps, recentSteps.length, turns, totalTokens > 0 ? 1 : 0)
  for (const s of effectiveRecentSteps) {
    const t = s.input + s.output + s.cacheRead + s.cacheWrite
    recentInpSum += s.input
    recentOutSum += s.output
    recentCrSum += s.cacheRead
    recentCwSum += s.cacheWrite
    addDaily(localDateKey(s.at || lastAt), t, s.isSummaryFallback ? reqTotal : 1, s.input, s.output, s.cacheRead, s.cacheWrite)
  }

  const remTokens = Math.max(0, totalTokens - (recentInpSum + recentOutSum + recentCrSum + recentCwSum))
  const remReqs = recentSteps.length > 0 ? Math.max(0, reqTotal - recentSteps.length) : 0
  const remInp = Math.max(0, uncachedInput - recentInpSum)
  const remOut = Math.max(0, output - recentOutSum)
  const remCr = Math.max(0, cacheRead - recentCrSum)
  const remCw = Math.max(0, cacheWrite - recentCwSum)
  if (remTokens > 0 || remReqs > 0) {
    addDaily(localDateKey(lastAt), remTokens, remReqs, remInp, remOut, remCr, remCw)
  }

  return {
    id: sanitizeIdentifier(sessionId, 'session'),
    project,
    isSubagent,
    imported: isImported,
    createdAt,
    lastAt,
    provider: byProviderModel[0]?.provider || defaultProvider,
    model: byProviderModel[0]?.model || defaultModel,
    turns,
    steps: reqTotal,
    uncachedInput,
    output,
    cacheRead,
    cacheWrite,
    totalTokens,
    realConsumedTokens,
    decodeMs,
    decodeTokens,
    ttftMs,
    ttftSteps,
    tokPerSec: avgTokPerSec,
    ttftSec: avgTtftSec,
    byProviderModel,
    recentSteps: effectiveRecentSteps,
    dailyBuckets,
  }
}
