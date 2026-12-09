import fs from 'node:fs'
import path from 'node:path'
import { atomicWriteText, resolveDshHome } from '../governance.mjs'
import { MAX_GLOBAL_REQUEST_LOG_ROWS, MAX_PROJECTION_FILE_BYTES, MAX_SESSION_ZSTD_BYTES, REQUESTS_INDEX_REL, REQUESTS_INDEX_SCHEMA, SAFE_SESSION_FILE_RE, SESSION_LOG_FILE_RE, USAGE_INDEX_REL, USAGE_INDEX_SCHEMA } from './helpers.mjs'
import { parseSessionProjectionRecord } from './projcache-parser.mjs'
import { parseDshSessionLogBuffer } from './zstd-log-parser.mjs'

export function discoverSessionLogFiles(dshHome) {
  const sessRoot = path.join(dshHome, 'sessions')
  if (!fs.existsSync(sessRoot)) return []
  const byDir = new Map()

  const walk = (dir, depth) => {
    if (depth > 3) return
    let entries
    try {
      entries = fs.readdirSync(dir, { withFileTypes: true })
    } catch {
      return
    }
    for (const ent of entries) {
      const fullPath = path.join(dir, ent.name)
      if (ent.isDirectory()) {
        walk(fullPath, depth + 1)
        continue
      }
      if (!ent.isFile()) continue
      const m = SESSION_LOG_FILE_RE.exec(ent.name)
      if (!m) continue
      const gen = m[1] ? Number(m[1]) : 1
      const isZstd = Boolean(m[2])
      const prev = byDir.get(dir)
      if (!prev || gen > prev.gen || (gen === prev.gen && !isZstd && prev.isZstd)) {
        byDir.set(dir, {
          dir,
          relKey: path.relative(sessRoot, fullPath).replace(/\\/g, '/'),
          fullPath,
          sessionId: path.basename(dir).replace(/^session-/, '') || path.basename(dir),
          gen,
          isZstd,
        })
      }
    }
  }

  walk(sessRoot, 0)
  return Array.from(byDir.values())
}

export function readRequestsIndex(dshHome) {
  const indexPath = path.join(dshHome, REQUESTS_INDEX_REL)
  try {
    const raw = fs.readFileSync(indexPath, 'utf8')
    const parsed = JSON.parse(raw)
    if (parsed && parsed.schemaVersion === REQUESTS_INDEX_SCHEMA && parsed.files && typeof parsed.files === 'object') {
      return parsed
    }
  } catch {
    // Missing or corrupt index; rebuild cleanly.
  }
  return { schemaVersion: REQUESTS_INDEX_SCHEMA, updatedAt: '', files: {} }
}

export function loadDshSessionLogsIndex(dshHome, { forceRefresh = false } = {}) {
  const home = resolveDshHome(dshHome)
  const discovered = discoverSessionLogFiles(home)
  const prevIndex = forceRefresh ? { schemaVersion: REQUESTS_INDEX_SCHEMA, updatedAt: '', files: {} } : readRequestsIndex(home)
  const prevFiles = prevIndex.files || {}
  const nextFiles = {}
  const sessionList = []
  let cacheHits = 0
  let reparsed = 0
  let excludedImported = 0
  let dirty = false

  for (const item of discovered) {
    let st
    try {
      st = fs.statSync(item.fullPath)
      if (!st.isFile() || st.size <= 0 || st.size > MAX_SESSION_ZSTD_BYTES) continue
    } catch {
      continue
    }

    const cached = prevFiles[item.relKey]
    if (cached && cached.mtimeMs === st.mtimeMs && cached.size === st.size && cached.summary) {
      nextFiles[item.relKey] = cached
      if (cached.summary.imported) {
        excludedImported += 1
      } else {
        sessionList.push(cached.summary)
      }
      cacheHits += 1
      continue
    }

    try {
      const rawBuf = fs.readFileSync(item.fullPath)
      const parsed = parseDshSessionLogBuffer(rawBuf, item.isZstd, {
        sessionId: item.sessionId,
        mtimeMs: st.mtimeMs,
      })
      if (!parsed) continue
      nextFiles[item.relKey] = { mtimeMs: st.mtimeMs, size: st.size, summary: parsed }
      if (parsed.imported) {
        excludedImported += 1
      } else {
        sessionList.push(parsed)
      }
      reparsed += 1
      dirty = true
    } catch {
      // Skip malformed session log cleanly.
    }
  }

  if (!dirty && Object.keys(prevFiles).length !== Object.keys(nextFiles).length) {
    dirty = true
  }

  if (dirty) {
    // Cap persisted per-request details across all files to MAX_GLOBAL_REQUEST_LOG_ROWS newest
    // while keeping compact summaries (totals/dailyBuckets/byProviderModel) for older sessions.
    const allRefs = []
    for (const [key, entry] of Object.entries(nextFiles)) {
      const reqs = Array.isArray(entry.summary?.requests) ? entry.summary.requests : []
      for (let i = 0; i < reqs.length; i += 1) {
        allRefs.push({ key, idx: i, at: reqs[i].at || 0 })
      }
    }
    if (allRefs.length > MAX_GLOBAL_REQUEST_LOG_ROWS) {
      allRefs.sort((a, b) => b.at - a.at)
      const keepPerKey = new Map()
      for (const ref of allRefs.slice(0, MAX_GLOBAL_REQUEST_LOG_ROWS)) {
        let arr = keepPerKey.get(ref.key)
        if (!arr) {
          arr = []
          keepPerKey.set(ref.key, arr)
        }
        arr.push(ref.idx)
      }
      for (const [key, entry] of Object.entries(nextFiles)) {
        const keepIndices = keepPerKey.get(key)
        if (!entry.summary) continue
        if (!keepIndices) {
          if (entry.summary.requests && entry.summary.requests.length > 0) {
            entry.summary.requests = []
          }
        } else if (keepIndices.length < (entry.summary.requests?.length || 0)) {
          const keepSet = new Set(keepIndices)
          entry.summary.requests = entry.summary.requests.filter((_, idx) => keepSet.has(idx))
        }
      }
    }

    try {
      atomicWriteText(
        path.join(home, REQUESTS_INDEX_REL),
        JSON.stringify({
          schemaVersion: REQUESTS_INDEX_SCHEMA,
          updatedAt: new Date().toISOString(),
          files: nextFiles,
        }),
      )
    } catch {
      // Index persistence is best-effort; never block metrics.
    }
  }

  return {
    sessions: sessionList,
    scannedLogFiles: discovered.length,
    cacheHits,
    reparsed,
    excludedImported,
  }
}

export function syncDshRequestIndex(options = {}) {
  const home = resolveDshHome(options.dshHome)
  const started = Date.now()
  const res = loadDshSessionLogsIndex(home, { forceRefresh: Boolean(options.forceRefresh) })
  let reqCount = 0
  for (const s of res.sessions) {
    reqCount += Array.isArray(s.requests) ? s.requests.length : 0
  }
  return {
    ok: true,
    indexPath: path.join('guard-state', 'dsh-requests-index.v1.json'),
    scannedLogFiles: res.scannedLogFiles,
    indexedSessions: res.sessions.length,
    indexedRequests: reqCount,
    cacheHits: res.cacheHits,
    reparsed: res.reparsed,
    excludedImported: res.excludedImported,
    elapsedMs: Date.now() - started,
  }
}

export function readUsageIndex(dshHome) {
  const indexPath = path.join(dshHome, USAGE_INDEX_REL)
  try {
    const raw = fs.readFileSync(indexPath, 'utf8')
    const parsed = JSON.parse(raw)
    if (parsed && parsed.schemaVersion === USAGE_INDEX_SCHEMA && parsed.sessions && typeof parsed.sessions === 'object') {
      return parsed
    }
  } catch {
    // Missing or invalid cache; rebuild cleanly.
  }
  return { schemaVersion: USAGE_INDEX_SCHEMA, updatedAt: '', sessions: {} }
}

export function loadSessionSummaries(dshHome, { forceRefresh = false } = {}) {
  const sessionsDir = path.join(dshHome, 'storages', 'session_projcache', 'sessions')
  if (!fs.existsSync(sessionsDir)) {
    return { records: [], scannedFiles: 0, cacheHits: 0, reparsed: 0, excludedImported: 0 }
  }

  let entries = []
  try {
    entries = fs.readdirSync(sessionsDir).filter((f) => SAFE_SESSION_FILE_RE.test(f))
  } catch {
    return { records: [], scannedFiles: 0, cacheHits: 0, reparsed: 0, excludedImported: 0 }
  }

  const prevIndex = forceRefresh ? { schemaVersion: USAGE_INDEX_SCHEMA, updatedAt: '', sessions: {} } : readUsageIndex(dshHome)
  const prevMap = prevIndex.sessions || {}
  const nextMap = {}
  const records = []
  let cacheHits = 0
  let reparsed = 0
  let excludedImported = 0
  let dirty = false

  for (const fileName of entries) {
    const fullPath = path.join(sessionsDir, fileName)
    let st
    try {
      st = fs.statSync(fullPath)
      if (!st.isFile() || st.size <= 0 || st.size > MAX_PROJECTION_FILE_BYTES) continue
    } catch {
      continue
    }
    const sessionId = fileName.slice(0, -5)
    const cached = prevMap[sessionId]
    if (cached && cached.mtimeMs === st.mtimeMs && cached.size === st.size && cached.summary) {
      nextMap[sessionId] = cached
      if (cached.summary.imported) excludedImported += 1
      else records.push(cached.summary)
      cacheHits += 1
      continue
    }

    try {
      const raw = fs.readFileSync(fullPath, 'utf8')
      const parsed = JSON.parse(raw)
      const summary = parseSessionProjectionRecord(sessionId, parsed, { mtimeMs: st.mtimeMs, size: st.size })
      nextMap[sessionId] = { mtimeMs: st.mtimeMs, size: st.size, summary }
      if (summary.imported) excludedImported += 1
      else records.push(summary)
      reparsed += 1
      dirty = true
    } catch {
      // Skip malformed JSON file gracefully.
    }
  }

  if (!dirty && Object.keys(prevMap).length !== Object.keys(nextMap).length) {
    dirty = true
  }
  if (dirty) {
    try {
      atomicWriteText(
        path.join(dshHome, USAGE_INDEX_REL),
        JSON.stringify({
          schemaVersion: USAGE_INDEX_SCHEMA,
          updatedAt: new Date().toISOString(),
          sessions: nextMap,
        }),
      )
    } catch {
      // Cache persistence is best-effort.
    }
  }

  return {
    records,
    scannedFiles: entries.length,
    cacheHits,
    reparsed,
    excludedImported,
  }
}

export function normalizeSessionIds(rawId) {
  return String(rawId || '').replace(/^session-/, '').trim()
}
