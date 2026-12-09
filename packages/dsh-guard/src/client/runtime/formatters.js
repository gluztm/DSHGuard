import { store } from './store.js'

export function formatTimeShort(value) {
  if (!value) return '--'
  try {
    const d = typeof value === 'number' ? new Date(value) : new Date(String(value))
    if (Number.isNaN(d.getTime())) return String(value).slice(0, 16)
    const now = new Date()
    const sameDay =
      d.getFullYear() === now.getFullYear() &&
      d.getMonth() === now.getMonth() &&
      d.getDate() === now.getDate()
    const hh = String(d.getHours()).padStart(2, '0')
    const mm = String(d.getMinutes()).padStart(2, '0')
    if (sameDay) return `${hh}:${mm}`
    return `${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')} ${hh}:${mm}`
  } catch {
    return String(value).slice(0, 16)
  }
}

export function formatCompactNum(v) {
  const n = Number(v) || 0
  if (n >= 1_000_000_000) return `${(n / 1_000_000_000).toFixed(2)}B`
  if (n >= 1_000_000) return `${(n / 1_000_000).toFixed(1)}M`
  if (n >= 1_000) return `${(n / 1_000).toFixed(1)}K`
  return String(Math.round(n))
}

export function formatCommaInt(v) {
  return Math.round(Number(v) || 0).toLocaleString('en-US')
}

export function formatMoney(v, digits = 2, symOverride) {
  const sym =
    symOverride ||
    (store.usagePricingConfig && store.usagePricingConfig.currency === 'CNY'
      ? '¥'
      : (store.usageData && store.usageData.currencySymbol) || '$')
  return `${sym}${(Number(v) || 0).toFixed(digits)}`
}

export function formatUsdVal(v, digits = 2) {
  return formatMoney(v, digits)
}

export function formatClockHms(ms) {
  if (!ms) return '--:--:--'
  try {
    const d = new Date(ms)
    const mm = String(d.getMonth() + 1).padStart(2, '0')
    const dd = String(d.getDate()).padStart(2, '0')
    const hh = String(d.getHours()).padStart(2, '0')
    const mi = String(d.getMinutes()).padStart(2, '0')
    const ss = String(d.getSeconds()).padStart(2, '0')
    return store.usageRange === '24h' ? `${hh}:${mi}:${ss}` : `${mm}-${dd} ${hh}:${mi}`
  } catch {
    return '--:--:--'
  }
}
