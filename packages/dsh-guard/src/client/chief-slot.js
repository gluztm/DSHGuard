import { API_BASE, VERSION } from './constants.js'
import { h, React } from './react-runtime.js'
import { fetchOverview } from './runtime/api-core.js'
import { formatCompactNum } from './runtime/formatters.js'
import { listeners, store } from './runtime/store.js'

function guardUiJsonSafe(val) {
  try {
    return JSON.parse(JSON.stringify(val))
  } catch {
    return {}
  }
}

function guardUiBuildSnapshot() {
  const data = store.data || {}
  const health = data.health || {}
  const activeProfile = data.activeProfile || health.activeProfile || 'web'
  const prof = (health.profiles && health.profiles[activeProfile]) || health.profile || {}
  const usage = store.usageData || null
  return guardUiJsonSafe({
    apiVersion: 'dsh-guard.ui/v1',
    version: data.version || VERSION,
    activeProfile,
    healthy: Boolean(health.healthy),
    issuesCount: Array.isArray(health.issues) ? health.issues.length : 0,
    brokenLinkCount: Number(prof.brokenLinkCount || 0),
    contractSummary: data.contractSummary || null,
    chiefBridge: data.chiefBridge || null,
    usageSummary: usage
      ? {
          range: usage.range || store.usageRange || 'all',
          sessions: Number(usage.overview?.sessions || 0),
          totalTokens: Number(usage.overview?.totalTokens || 0),
          totalCostUsd: Number(usage.costSummary?.totalCostUsd || 0),
          totalCostCny: Number(usage.costSummary?.totalCostCny || 0),
          currency: usage.currency || 'USD',
        }
      : null,
    checkedAt: store.checkedAt || data.checkedAt || 0,
  })
}

export function createGuardUiBus() {
  return Object.freeze({
    apiVersion: 'dsh-guard.ui/v1',
    getSnapshot: () => guardUiBuildSnapshot(),
    subscribe(fn) {
      if (typeof fn !== 'function') return () => {}
      const listener = () => {
        try {
          fn(guardUiBuildSnapshot())
        } catch {
          // Ignore subscriber errors from host or sibling plugins.
        }
      }
      listeners.add(listener)
      return () => listeners.delete(listener)
    },
    refresh: () => fetchOverview(true),
  })
}

function guardUiDetectZh(props) {
  if (props && props.lang) return String(props.lang).toLowerCase().startsWith('zh')
  if (store.lang) return store.lang !== 'en'
  if (typeof document !== 'undefined' && document.documentElement && document.documentElement.lang) {
    return !String(document.documentElement.lang).toLowerCase().startsWith('en')
  }
  return true
}

export function ChiefGuardExtensionCard(props) {
  const [bridgeRes, setBridgeRes] = React.useState(null)
  const [loading, setLoading] = React.useState(true)
  const [errMsg, setErrMsg] = React.useState('')
  const isZh = guardUiDetectZh(props)

  const loadBridge = React.useCallback((forceRefresh = false) => {
    setLoading(true)
    setErrMsg('')
    const qs = forceRefresh ? '?range=24h&refresh=1' : '?range=24h'
    return fetch(`/${API_BASE}/contract/bridge${qs}`, { credentials: 'same-origin' })
      .then((res) =>
        res.json().then((json) => {
          if (!res.ok || !json || json.ok === false) {
            throw new Error((json && json.error) || `HTTP ${res.status}`)
          }
          return json
        }),
      )
      .then((json) => {
        setBridgeRes(json)
        setLoading(false)
      })
      .catch((err) => {
        setErrMsg(err && err.message ? String(err.message) : 'Failed to load bridge snapshot')
        setLoading(false)
      })
  }, [])

  React.useEffect(() => {
    let cancelled = false
    setLoading(true)
    fetch(`/${API_BASE}/contract/bridge?range=24h`, { credentials: 'same-origin' })
      .then((res) =>
        res.json().then((json) => {
          if (!res.ok || !json || json.ok === false) {
            throw new Error((json && json.error) || `HTTP ${res.status}`)
          }
          return json
        }),
      )
      .then((json) => {
        if (cancelled) return
        setBridgeRes(json)
        setLoading(false)
      })
      .catch((err) => {
        if (cancelled) return
        setErrMsg(err && err.message ? String(err.message) : 'Failed to load bridge snapshot')
        setLoading(false)
      })
    return () => {
      cancelled = true
    }
  }, [])

  const snap = (bridgeRes && bridgeRes.snapshot) || null
  const health = (snap && snap.health) || null
  const usage = (snap && snap.usage) || null
  const contract = (snap && snap.contract) || { pendingPlans: 0, openTickets: 0 }
  const isHealthy = health ? Boolean(health.healthy) : true
  const issues = health && Array.isArray(health.issues) ? health.issues.slice(0, 2) : []
  const ctxMeta = (health && health.context) || null
  const sym = usage && usage.currency === 'CNY' ? '¥' : '$'
  const costNum = usage ? (usage.currency === 'CNY' ? usage.totalCostCny : usage.totalCostUsd) : 0

  const cardStyle = {
    border: '1px solid var(--cui-border, var(--dnb-border, rgba(128,128,128,0.22)))',
    background: 'var(--cui-card, var(--dnb-card, rgba(128,128,128,0.08)))',
    color: 'var(--cui-text, var(--dnb-text, inherit))',
    borderRadius: 10,
    padding: '10px 12px',
    marginTop: 8,
    display: 'flex',
    flexDirection: 'column',
    gap: 8,
    fontSize: 12,
  }
  const pillStyle = (tone) => ({
    display: 'inline-flex',
    alignItems: 'center',
    padding: '2px 7px',
    borderRadius: 999,
    fontSize: 10.5,
    fontWeight: 600,
    border: '1px solid var(--cui-border, var(--dnb-border, rgba(128,128,128,0.25)))',
    background:
      tone === 'ok'
        ? 'rgba(16, 185, 129, 0.14)'
        : tone === 'warn'
          ? 'rgba(245, 158, 11, 0.16)'
          : 'rgba(128, 128, 128, 0.12)',
    color:
      tone === 'ok'
        ? 'var(--cui-ok, #10b981)'
        : tone === 'warn'
          ? 'var(--cui-warn, #f59e0b)'
          : 'var(--cui-muted, var(--dnb-muted, inherit))',
  })

  return h(
    'div',
    { style: cardStyle, 'data-dsh-guard-chief-card': '1' },
    h(
      'div',
      { style: { display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' } },
      h(
        'div',
        { style: { display: 'flex', alignItems: 'center', gap: 6, flexWrap: 'wrap' } },
        h('strong', { style: { fontSize: 12.5 } }, isZh ? 'DSH Guard 实时态势' : 'DSH Guard Live Status'),
        h('span', { style: pillStyle('muted') }, 'dsh-guard.service/v1'),
        health
          ? h(
              'span',
              { style: pillStyle(isHealthy ? 'ok' : 'warn') },
              isHealthy
                ? isZh
                  ? '健康'
                  : 'Healthy'
                : isZh
                  ? `需关注 (${issues.length || health.issues?.length || 1})`
                  : `Attention (${issues.length || health.issues?.length || 1})`,
            )
          : null,
      ),
      h(
        'button',
        {
          type: 'button',
          className: 'dnb-mini-btn',
          disabled: loading,
          onClick: () => void loadBridge(true),
          style: {
            cursor: loading ? 'wait' : 'pointer',
            borderRadius: 6,
            padding: '3px 9px',
            fontSize: 11,
            border: '1px solid var(--cui-border, var(--dnb-border, rgba(128,128,128,0.28)))',
            background: 'transparent',
            color: 'var(--cui-text, var(--dnb-text, inherit))',
          },
        },
        loading ? (isZh ? '刷新中…' : 'Refreshing…') : isZh ? '刷新态势' : 'Refresh',
      ),
    ),
    errMsg
      ? h(
          'div',
          { style: { fontSize: 11, color: 'var(--cui-warn, #f59e0b)' } },
          errMsg,
        )
      : snap
        ? h(
            'div',
            {
              style: {
                display: 'grid',
                gridTemplateColumns: 'repeat(auto-fit, minmax(120px, 1fr))',
                gap: 6,
                fontSize: 11.5,
                color: 'var(--cui-muted, var(--dnb-muted, inherit))',
              },
            },
            h(
              'div',
              null,
              `${isZh ? '运行端' : 'Profile'}: `,
              h('strong', { style: { color: 'var(--cui-text, var(--dnb-text, inherit))' } }, snap.target || snap.activeProfile),
            ),
            h(
              'div',
              null,
              `${isZh ? '上下文' : 'Context'}: `,
              h(
                'strong',
                { style: { color: 'var(--cui-text, var(--dnb-text, inherit))' } },
                ctxMeta ? `${ctxMeta.level} · ~${formatCompactNum(ctxMeta.estimatedBaseTokens)}` : '--',
              ),
            ),
            h(
              'div',
              null,
              `${isZh ? '24h 用量' : '24h Usage'}: `,
              h(
                'strong',
                { style: { color: 'var(--cui-text, var(--dnb-text, inherit))' } },
                usage ? `${formatCompactNum(usage.totalTokens)} (${sym}${Number(costNum || 0).toFixed(2)})` : '--',
              ),
            ),
            h(
              'div',
              null,
              `${isZh ? '变更单 / 工单' : 'Plans / Tickets'}: `,
              h(
                'strong',
                { style: { color: 'var(--cui-text, var(--dnb-text, inherit))' } },
                `${contract.pendingPlans || 0} / ${contract.openTickets || 0}`,
              ),
            ),
          )
        : h(
            'div',
            { style: { fontSize: 11, color: 'var(--cui-muted, var(--dnb-muted, inherit))' } },
            isZh ? '正在读取 DSH Guard 状态…' : 'Loading DSH Guard status…',
          ),
    issues.length > 0
      ? h(
          'div',
          { style: { fontSize: 11, color: 'var(--cui-warn, #f59e0b)', lineHeight: 1.4 } },
          issues.map((msg, idx) => h('div', { key: idx }, `• ${msg}`)),
        )
      : null,
  )
}
