import zlib from 'node:zlib'
import { IMPORTED_SOURCE_RE, MAX_DECOMPRESSED_PER_FILE, MAX_LINE_BYTES, ZSTD_MAGIC, ZSTD_SKIP_MAX, ZSTD_SKIP_MIN, isWrapperProvider, localDateKey, normalizeStatusCode, sanitizeIdentifier, sanitizeProjectName, toSafeNum, unwrapProvider } from './helpers.mjs'

export function extractStreamTiming(stream, stepStartMs, endMs) {
  if (!Array.isArray(stream) || stream.length === 0) {
    const durSec = stepStartMs > 0 && endMs > stepStartMs ? Number(((endMs - stepStartMs) / 1000).toFixed(2)) : 0
    return { firstTokenMs: 0, lastTokenMs: 0, ttftSec: 0, decodeMs: 0, durSec }
  }
  let firstTokenMs = 0
  let lastTokenMs = 0
  for (const item of stream) {
    if (!item || typeof item !== 'object') continue
    const baseTs = Number(item.time || item.at || item.time0 || 0)
    if (Number.isFinite(baseTs) && baseTs > 1e12) {
      if (firstTokenMs === 0 || baseTs < firstTokenMs) firstTokenMs = baseTs
      if (baseTs > lastTokenMs) lastTokenMs = baseTs
      if (Array.isArray(item.dt) && item.dt.length > 0) {
        let sumDt = 0
        for (const d of item.dt) {
          const dn = Number(d)
          if (Number.isFinite(dn) && dn > 0) sumDt += dn
        }
        if (baseTs + sumDt > lastTokenMs) lastTokenMs = baseTs + sumDt
      }
    }
  }
  const ttftSec =
    stepStartMs > 0 && firstTokenMs >= stepStartMs
      ? Number(Math.min(600, (firstTokenMs - stepStartMs) / 1000).toFixed(2))
      : 0
  const decodeMs = firstTokenMs > 0 && lastTokenMs > firstTokenMs ? lastTokenMs - firstTokenMs : 0
  const durSec = stepStartMs > 0 && endMs > stepStartMs ? Number(((endMs - stepStartMs) / 1000).toFixed(2)) : 0
  return { firstTokenMs, lastTokenMs, ttftSec, decodeMs, durSec }
}

export function scanZstdFrame(buf, offset) {
  if (buf.length - offset < 4) return { status: 'incomplete' }
  const magic = buf.readUInt32LE(offset)
  if (magic >= ZSTD_SKIP_MIN && magic <= ZSTD_SKIP_MAX) {
    if (buf.length - offset < 8) return { status: 'incomplete' }
    const size = buf.readUInt32LE(offset + 4)
    const end = offset + 8 + size
    return end <= buf.length ? { status: 'complete', end, skippable: true } : { status: 'incomplete' }
  }
  if (magic !== ZSTD_MAGIC) return { status: 'invalid' }
  if (buf.length - offset < 5) return { status: 'incomplete' }
  const fhd = buf[offset + 4]
  const fcsFlag = (fhd >>> 6) & 3
  const singleSeg = (fhd & 0x20) !== 0
  const checksum = (fhd & 0x04) !== 0
  const dictFlag = fhd & 3
  const dictBytes = dictFlag === 0 ? 0 : dictFlag === 1 ? 1 : dictFlag === 2 ? 2 : 4
  const fcsBytes = fcsFlag === 0 ? (singleSeg ? 1 : 0) : fcsFlag === 1 ? 2 : fcsFlag === 2 ? 4 : 8
  let pos = offset + 5 + (singleSeg ? 0 : 1) + dictBytes + fcsBytes
  if (pos > buf.length) return { status: 'incomplete' }
  for (;;) {
    if (buf.length - pos < 3) return { status: 'incomplete' }
    const bh = buf.readUIntLE(pos, 3)
    pos += 3
    const last = (bh & 1) !== 0
    const btype = (bh >>> 1) & 3
    const bsize = bh >>> 3
    if (btype === 3) return { status: 'invalid' }
    const payload = btype === 1 ? 1 : bsize
    if (buf.length - pos < payload) return { status: 'incomplete' }
    pos += payload
    if (last) break
  }
  if (checksum) {
    if (buf.length - pos < 4) return { status: 'incomplete' }
    pos += 4
  }
  return { status: 'complete', end: pos }
}

export function decompressZstdText(buf) {
  if (typeof zlib.zstdDecompressSync !== 'function') return ''
  const parts = []
  let offset = 0
  let totalDecompressed = 0
  while (offset < buf.length) {
    const frame = scanZstdFrame(buf, offset)
    if (frame.status !== 'complete') break
    if (!frame.skippable) {
      const remaining = MAX_DECOMPRESSED_PER_FILE - totalDecompressed
      if (remaining <= 0) break
      try {
        const chunk = zlib.zstdDecompressSync(buf.subarray(offset, frame.end), {
          maxOutputLength: Math.min(remaining, 32 * 1024 * 1024),
        })
        totalDecompressed += chunk.length
        parts.push(chunk)
      } catch {
        // Ignore truncated/corrupt tail frames safely.
        break
      }
    }
    offset = frame.end
  }
  if (parts.length === 0) return ''
  return Buffer.concat(parts).toString('utf8')
}

export function parseDshSessionLogBuffer(rawBuf, isZstd, fallbackMeta = {}) {
  let text = ''
  if (Buffer.isBuffer(rawBuf)) {
    text = isZstd ? decompressZstdText(rawBuf) : rawBuf.toString('utf8')
  } else if (typeof rawBuf === 'string') {
    text = rawBuf
  }
  if (!text) return null

  const lines = text.split('\n')
  let sessionId = sanitizeIdentifier(fallbackMeta.sessionId, 'session')
  let project = sanitizeIdentifier(fallbackMeta.project, '未分类')
  let createdAt = 0
  let lastAt = Math.round(toSafeNum(fallbackMeta.mtimeMs))
  let seedLength = null
  let isSubagent = false
  let imported = false
  let currentProvider = 'unknown'
  let currentModel = 'unknown'

  const stepStarts = new Map()
  const records = []

  // First lightweight pass only over header & structural markers
  for (let i = 0; i < lines.length; i += 1) {
    const line = lines[i]
    if (!line || line.length > MAX_LINE_BYTES) continue
    const head = line.slice(0, 96)
    if (
      !head.includes('"session"') &&
      !head.includes('"session/end-seed"') &&
      !head.includes('"request/header"') &&
      !head.includes('"model/selection"') &&
      !head.includes('"step/start"') &&
      !head.includes('"assistant/message"') &&
      !head.includes('"assistant/chunk"') &&
      !head.includes('"compaction/summary"') &&
      !head.includes('"llm/retry"')
    ) {
      continue
    }
    let ev
    try {
      ev = JSON.parse(line)
    } catch {
      continue
    }
    if (!ev || typeof ev !== 'object') continue

    const type = String(ev.type || '')
    const evTime = Math.round(toSafeNum(ev.time))
    if (evTime > lastAt) lastAt = evTime

    if (type === 'session') {
      if (typeof ev.id === 'string' && ev.id) sessionId = sanitizeIdentifier(ev.id, sessionId)
      if (ev.cwd) project = sanitizeProjectName(ev.cwd)
      if (Number(ev.createdAt) > 0) createdAt = Math.round(Number(ev.createdAt))
      if (Number.isSafeInteger(ev.seedLength) && ev.seedLength >= 0) seedLength = ev.seedLength
      if (Number(ev.delegationDepth) > 0 || (typeof ev.parentSession === 'string' && ev.parentSession)) {
        isSubagent = true
      }
      if (
        ev.imported === true ||
        Boolean(ev.importedFrom) ||
        Boolean(ev.importSource) ||
        (typeof ev.source === 'string' && ev.source && IMPORTED_SOURCE_RE.test(ev.source))
      ) {
        imported = true
      }
      continue
    }

    if (type === 'session/end-seed' && ev.data && ev.data.inherited === true && Number.isSafeInteger(ev.seq)) {
      seedLength = ev.seq
      continue
    }

    if (type === 'model/selection') {
      const lu = ev.data?.lastUsed || ev.data?.selected || ev.data
      if (lu && typeof lu.provider === 'string' && lu.provider) currentProvider = sanitizeIdentifier(lu.provider, currentProvider)
      if (lu && typeof lu.model === 'string' && lu.model) currentModel = sanitizeIdentifier(lu.model, currentModel)
      continue
    }

    if (type === 'request/header') {
      const cfg = ev.data?.header?.config
      if (cfg && typeof cfg.provider === 'string' && cfg.provider) currentProvider = sanitizeIdentifier(cfg.provider, currentProvider)
      if (cfg && typeof cfg.model === 'string' && cfg.model) currentModel = sanitizeIdentifier(cfg.model, currentModel)
      continue
    }

    if (type === 'step/start') {
      const turn = ev.data?.turn ?? 0
      const step = ev.data?.step ?? 0
      if (evTime > 0) stepStarts.set(`${turn}:${step}`, evTime)
      continue
    }

    records.push(ev)
  }

  if (imported) {
    return {
      sessionId,
      project,
      isSubagent,
      imported: true,
      createdAt: Math.round(createdAt),
      lastAt: Math.round(lastAt),
      requests: [],
      retryCount: 0,
    }
  }

  // Re-walk filtered structural events sequentially with seed exclusion and wrapper deduplication.
  let curProv = currentProvider
  let curMod = currentModel
  const stepMap = new Map()
  const retryList = []
  const compactionList = []
  const recentFingerprints = []
  const plainFingerprints = new Map()

  // Pre-collect non-wrapper fingerprints to dedupe wrapper/upstream duplicates
  let preProv = 'unknown'
  let preMod = 'unknown'
  for (const ev of records) {
    if (ev.type === 'request/header') {
      const cfg = ev.data?.header?.config
      if (cfg?.provider) preProv = cfg.provider
      if (cfg?.model) preMod = cfg.model
      continue
    }
    if (ev.type === 'assistant/message' && ev.data?.usage) {
      const src = ev.data?.message?.source || {}
      const p = src.provider || preProv
      const m = src.model || preMod
      if (!isWrapperProvider(p)) {
        const u = ev.data.usage
        const fp = `${m}|${toSafeNum(u.inputTokens)}|${toSafeNum(u.outputTokens)}|${toSafeNum(u.cacheReadTokens)}|${toSafeNum(u.cacheWriteTokens)}`
        const arr = plainFingerprints.get(fp) || []
        arr.push(toSafeNum(ev.time))
        plainFingerprints.set(fp, arr)
      }
    }
  }

  for (const ev of records) {
    const type = String(ev.type || '')
    if (type === 'request/header') {
      const cfg = ev.data?.header?.config
      if (cfg?.provider) curProv = sanitizeIdentifier(cfg.provider, curProv)
      if (cfg?.model) curMod = sanitizeIdentifier(cfg.model, curMod)
      continue
    }
    if (type === 'model/selection') {
      const lu = ev.data?.lastUsed || ev.data?.selected || ev.data
      if (lu?.provider) curProv = sanitizeIdentifier(lu.provider, curProv)
      if (lu?.model) curMod = sanitizeIdentifier(lu.model, curMod)
      continue
    }

    const evTime = Math.round(toSafeNum(ev.time))
    const isSeed =
      seedLength !== null && Number.isSafeInteger(ev.seq) && ev.seq >= 0
        ? ev.seq < seedLength
        : seedLength !== 0 && createdAt > 0 && evTime > 0 && evTime < createdAt
    if (isSeed) continue

    if (type === 'llm/retry') {
      const d = ev.data || {}
      const failure = d.failure && typeof d.failure === 'object' ? d.failure : {}
      const prov = unwrapProvider(sanitizeIdentifier(d.provider || curProv, 'unknown'))
      const mod = sanitizeIdentifier(d.model || curMod, 'unknown')
      const rawStatus = failure.statusCode || failure.status || 0
      const errCode = sanitizeIdentifier(failure.code || failure.kind || 'RETRY', 'RETRY')
      retryList.push({
        id: `${sessionId}:retry:${ev.seq || retryList.length}`,
        at: Math.round(evTime || lastAt),
        sid: sessionId,
        proj: project,
        app: isSubagent ? 'subagent' : 'main',
        prov,
        mod,
        in: 0,
        out: 0,
        cr: 0,
        cw: 0,
        rs: 0,
        st: Number(rawStatus) > 0 ? Number(rawStatus) : 0,
        err: errCode,
        sr: 'retry',
        tps: 0,
        ttft: 0,
        dur: d.delayMs > 0 ? Number((Number(d.delayMs) / 1000).toFixed(2)) : 0,
      })
      continue
    }

    if (type === 'compaction/summary' && ev.data?.usage) {
      const d = ev.data
      const u = d.usage
      const src = d.message?.source || {}
      const prov = unwrapProvider(sanitizeIdentifier(src.provider || d.provider || curProv, 'unknown'))
      const mod = sanitizeIdentifier(src.model || d.model || curMod, 'unknown')
      const inp = toSafeNum(u.inputTokens)
      const out = toSafeNum(u.outputTokens)
      const cr = toSafeNum(u.cacheReadTokens)
      const cw = toSafeNum(u.cacheWriteTokens)
      const rs = toSafeNum(u.reasoningTokens)
      if (inp + out + cr + cw === 0) continue
      compactionList.push({
        id: `${sessionId}:cmp:${ev.seq || compactionList.length}`,
        at: Math.round(evTime || lastAt),
        sid: sessionId,
        proj: project,
        app: 'compaction',
        prov,
        mod,
        in: inp,
        out,
        cr,
        cw,
        rs,
        st: 200,
        err: '',
        sr: 'compaction',
        tps: 0,
        ttft: 0,
        dur: 0,
      })
      continue
    }

    let u = null
    let isMsg = false
    if (type === 'assistant/message' && ev.data?.usage) {
      u = ev.data.usage
      isMsg = true
    } else if (type === 'assistant/chunk' && ev.data?.chunk?.type === 'usage' && ev.data.chunk.usage) {
      u = ev.data.chunk.usage
    } else {
      continue
    }

    const d = ev.data || {}
    const turn = Number(d.turn) || 0
    const step = Number(d.step) || 0
    const src = d.message?.source || {}
    const rawProv = sanitizeIdentifier(src.provider || d.provider || curProv, 'unknown')
    const mod = sanitizeIdentifier(src.model || d.model || curMod, 'unknown')
    const prov = unwrapProvider(rawProv)

    const inp = toSafeNum(u.inputTokens)
    const out = toSafeNum(u.outputTokens)
    const cr = toSafeNum(u.cacheReadTokens)
    const cw = toSafeNum(u.cacheWriteTokens)
    const rs = toSafeNum(u.reasoningTokens)
    if (inp + out + cr + cw === 0) continue

    const stepKey = `${turn}:${step}`
    const stepStartMs = stepStarts.get(stepKey) || 0
    const at = Math.round(stepStartMs > 0 ? stepStartMs : evTime || lastAt)

    if (isWrapperProvider(rawProv)) {
      const fp = `${mod}|${inp}|${out}|${cr}|${cw}`
      const plainTimes = plainFingerprints.get(fp)
      if (plainTimes && plainTimes.some((t) => Math.abs(t - evTime) <= 15_000)) {
        continue
      }
      if (recentFingerprints.some((x) => x.fp === fp && Math.abs(x.at - at) <= 15_000)) {
        continue
      }
      recentFingerprints.push({ fp, at })
    }

    const stopReason = sanitizeIdentifier(
      src.replayState?.response?.stopReason || d.stopReason || (isMsg ? 'stop' : 'stream'),
      'stop',
    )
    const timing = isMsg ? extractStreamTiming(d.stream, stepStartMs, evTime) : { ttftSec: 0, decodeMs: 0, durSec: 0 }
    const rawTps = timing.decodeMs >= 100 && out > 0 ? Number(((out * 1000) / timing.decodeMs).toFixed(1)) : 0
    const tps = rawTps > 0 && rawTps <= 2000 ? rawTps : 0

    const existing = stepMap.get(stepKey)
    if (existing && !isMsg) {
      continue
    }
    stepMap.set(stepKey, {
      id: `${sessionId}:${turn}:${step}`,
      at,
      sid: sessionId,
      proj: project,
      app: isSubagent ? 'subagent' : 'main',
      prov,
      mod,
      in: inp,
      out,
      cr,
      cw,
      rs,
      st: normalizeStatusCode(d.statusCode || d.status, stopReason),
      err: '',
      sr: stopReason,
      tps,
      ttft: timing.ttftSec,
      dur: timing.durSec,
    })
  }

  const allRequests = [...stepMap.values(), ...compactionList, ...retryList]
  allRequests.sort((a, b) => b.at - a.at)

  let sumIn = 0
  let sumOut = 0
  let sumCr = 0
  let sumCw = 0
  let okCount = 0
  let decodeSumMs = 0
  let decodeSumTok = 0
  let ttftSumSec = 0
  let ttftCount = 0
  const byPm = new Map()
  const dailyBuckets = {}

  for (const r of allRequests) {
    if (r.sr === 'retry') continue
    okCount += 1
    sumIn += r.in
    sumOut += r.out
    sumCr += r.cr
    sumCw += r.cw
    if (r.tps > 0 && r.out > 0) {
      decodeSumTok += r.out
      decodeSumMs += (r.out * 1000) / r.tps
    }
    if (r.ttft > 0) {
      ttftSumSec += r.ttft
      ttftCount += 1
    }
    const pmKey = `${r.prov}\0${r.mod}`
    const prevPm = byPm.get(pmKey) || { prov: r.prov, mod: r.mod, reqs: 0, in: 0, out: 0, cr: 0, cw: 0 }
    prevPm.reqs += 1
    prevPm.in += r.in
    prevPm.out += r.out
    prevPm.cr += r.cr
    prevPm.cw += r.cw
    byPm.set(pmKey, prevPm)

    const dk = localDateKey(r.at || lastAt)
    if (dk) {
      const db = dailyBuckets[dk] || { tokens: 0, requests: 0, input: 0, output: 0, cacheRead: 0, cacheWrite: 0 }
      db.tokens += r.in + r.out + r.cr + r.cw
      db.requests += 1
      db.input += r.in
      db.output += r.out
      db.cacheRead += r.cr
      db.cacheWrite += r.cw
      dailyBuckets[dk] = db
    }
  }

  const primaryPm = Array.from(byPm.values()).sort((a, b) => b.in + b.out + b.cr - (a.in + a.out + a.cr))[0]

  return {
    sessionId,
    project,
    isSubagent,
    imported: false,
    createdAt: Math.round(createdAt || (allRequests.length > 0 ? allRequests[allRequests.length - 1].at : lastAt)),
    lastAt: Math.round(allRequests.length > 0 ? Math.max(lastAt, allRequests[0].at) : lastAt),
    provider: primaryPm?.prov || unwrapProvider(curProv),
    model: primaryPm?.mod || curMod,
    steps: okCount,
    retryCount: retryList.length,
    uncachedInput: sumIn,
    output: sumOut,
    cacheRead: sumCr,
    cacheWrite: sumCw,
    totalTokens: sumIn + sumOut + sumCr + sumCw,
    decodeMs: Math.round(decodeSumMs),
    decodeTokens: decodeSumTok,
    ttftMs: Math.round(ttftSumSec * 1000),
    ttftSteps: ttftCount,
    tokPerSec: decodeSumMs > 0 && decodeSumTok > 0 ? Number(((decodeSumTok * 1000) / decodeSumMs).toFixed(1)) : 0,
    ttftSec: ttftCount > 0 ? Number((ttftSumSec / ttftCount).toFixed(2)) : 0,
    byProviderModel: Array.from(byPm.values()),
    dailyBuckets,
    requests: allRequests,
  }
}
