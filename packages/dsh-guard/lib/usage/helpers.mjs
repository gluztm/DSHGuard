import path from 'node:path'
import { calculateRequestCost } from '../pricing.mjs'

export const USAGE_INDEX_REL = path.join('guard-state', 'usage-index.v1.json')
export const USAGE_INDEX_SCHEMA = 2
export const REQUESTS_INDEX_REL = path.join('guard-state', 'dsh-requests-index.v1.json')
export const REQUESTS_INDEX_SCHEMA = 1
export const XIYOUJI_TOKENS_PER_BOOK = 781_000

export const MAX_PROJECTION_FILE_BYTES = 32 * 1024 * 1024
export const MAX_SESSION_ZSTD_BYTES = 32 * 1024 * 1024
export const MAX_DECOMPRESSED_PER_FILE = 128 * 1024 * 1024
export const MAX_LINE_BYTES = 2 * 1024 * 1024
export const MAX_RECENT_STEPS_PER_SESSION = 400
export const MAX_GLOBAL_REQUEST_LOG_ROWS = 5000
export const SAFE_SESSION_FILE_RE = /^[a-zA-Z0-9._-]+\.json$/
export const SESSION_LOG_FILE_RE = /^session(?:\.v(\d+))?\.jsonl(\.zstd)?$/

export const ZSTD_MAGIC = 0xfd2fb528
export const ZSTD_SKIP_MIN = 0x184d2a50
export const ZSTD_SKIP_MAX = 0x184d2a5f

export const IMPORTED_SOURCE_RE = /(?:claude[-_ ]?code|codex|chatgpt|antigravity|cursor|windsurf|cline|external|import)/i

export function calcXiyoujiBooks(totalTokens) {
  const n = Number(totalTokens) || 0
  if (n <= 0) return 0
  return Math.round(n / XIYOUJI_TOKENS_PER_BOOK)
}

export function normalizeUsageRange(raw) {
  const v = String(raw || '').trim().toLowerCase()
  if (v === '24h' || v === '1d' || v === 'day') return '24h'
  if (v === '7d' || v === '7') return '7d'
  if (v === '30d' || v === '30') return '30d'
  return 'all'
}

export function formatAppSourceLabel(appKind) {
  const k = String(appKind || '').trim().toLowerCase()
  if (k === 'subagent') return 'DSH 子代理'
  if (k === 'compaction' || k === 'summary') return 'DSH 摘要'
  return 'DSH 主会话'
}

export function estimateModelCostUsd(model, uncachedInput = 0, output = 0, cacheRead = 0, cacheWrite = 0, provider = '') {
  const res = calculateRequestCost(
    {
      provider,
      model,
      input: uncachedInput,
      output,
      cacheRead,
      cacheWrite,
      atMs: 0,
    },
    { currency: 'USD', peakPricingEnabled: false },
  )
  return res.costUsd
}

export function toSafeNum(val) {
  const n = Number(val)
  return Number.isFinite(n) && n > 0 ? n : 0
}

export function localDateKey(ms) {
  const d = new Date(ms)
  if (!Number.isFinite(d.getTime())) return ''
  const y = d.getFullYear()
  const m = String(d.getMonth() + 1).padStart(2, '0')
  const day = String(d.getDate()).padStart(2, '0')
  return `${y}-${m}-${day}`
}

export function formatHourKey(ms) {
  const d = new Date(ms)
  if (!Number.isFinite(d.getTime())) return ''
  const y = d.getFullYear()
  const m = String(d.getMonth() + 1).padStart(2, '0')
  const day = String(d.getDate()).padStart(2, '0')
  const hh = String(d.getHours()).padStart(2, '0')
  return `${y}-${m}-${day} ${hh}:00`
}

export function sanitizeProjectName(rawWorkDir) {
  const s = String(rawWorkDir || '').trim().replace(/[\\/]+$/, '')
  if (!s) return '未分类'
  const base = path.basename(s)
  return base || '未分类'
}

export function sanitizeIdentifier(raw, fallback) {
  const s = String(raw || '').trim()
  if (!s) return fallback
  return s.slice(0, 96)
}

export function normalizeStatusCode(rawCode, stopReason = '') {
  const n = Number(rawCode)
  if (Number.isInteger(n) && n >= 100 && n <= 599) return n
  const sr = String(stopReason || '').trim().toLowerCase()
  if (sr === 'error' || sr === 'failed') return 500
  if (sr === 'aborted' || sr === 'cancelled' || sr === 'canceled') return 499
  return 200
}

export function isWrapperProvider(provider) {
  const p = String(provider || '').trim().toLowerCase()
  return p.startsWith('modlens-') || p === 'deepseek-modlens'
}

export function unwrapProvider(provider) {
  const raw = String(provider || '').trim().toLowerCase()
  if (!raw) return 'unknown'
  if (raw === 'deepseek-modlens') return 'deepseek-official'
  if (raw.startsWith('modlens-')) return raw.slice(8) || 'unknown'
  if (raw.startsWith('llm-')) return raw.slice(4) || 'unknown'
  return raw
}
