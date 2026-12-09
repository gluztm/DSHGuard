import { h } from '../react-runtime.js'
import { formatClockHms, formatCommaInt, formatCompactNum, formatMoney } from '../runtime/formatters.js'
import { patch } from '../runtime/store.js'

export function formatMetricTick(metricKey, curSym, val) {
  if (metricKey === 'requests') return formatCompactNum(val)
  if (metricKey === 'tokens') return formatCompactNum(val)
  if (metricKey === 'cache') return `${Number(val || 0).toFixed(0)}%`
  return val >= 100 ? `${curSym}${Math.round(val)}` : val >= 1 ? `${curSym}${val.toFixed(1)}` : `${curSym}${val.toFixed(2)}`
}

export function renderReqTable(ctx, rowsList, allowSelect) {
  const { state, t, curSym } = ctx
  return h(
  'div',
  { className: 'dshg-table-wrap' },
  h(
    'table',
    { className: 'dshg-table' },
    h(
      'thead',
      null,
      h(
        'tr',
        null,
        h('th', null, t.usageColTime),
        !state.usageReqCompactCols ? h('th', null, t.usageColApp) : null,
        h('th', null, t.usageColProvider),
        h('th', null, t.usageColModel),
        h('th', null, t.usageColStatus),
        h('th', null, t.usageColCost),
        h('th', null, t.usageColInput),
        h('th', null, t.usageColOutput),
        h('th', null, t.usageColCache),
        !state.usageReqCompactCols ? h('th', null, t.usageColSpeed) : null,
        !state.usageReqCompactCols ? h('th', null, t.usageColTtft) : null,
      ),
    ),
    h(
      'tbody',
      null,
      ...rowsList.map((row, idx) => {
        const isErr = row.stopReason === 'retry' || row.statusCode >= 400 || row.statusCode === 0
        const stLabel = row.stopReason === 'retry' ? row.errorCode || 'RETRY' : String(row.statusCode || 200)
        const isActive = allowSelect && state.usageSelectedReq && state.usageSelectedReq.id === row.id
        return h(
          'tr',
          {
            key: row.id || `${row.at}-${idx}`,
            className: `${allowSelect ? 'dshg-row-clickable' : ''}${isActive ? ' dshg-row-active' : ''}`,
            onClick: allowSelect
              ? () => patch({ usageSelectedReq: isActive ? null : row })
              : undefined,
          },
          h('td', null, formatClockHms(row.at)),
          !state.usageReqCompactCols ? h('td', null, row.source || 'DSH 主会话') : null,
          h('td', null, row.provider),
          h('td', { title: row.model }, row.model),
          h('td', { className: isErr ? 'dshg-status-err' : 'dshg-status-ok' }, stLabel),
          h('td', { style: { fontWeight: 600 }, title: row.rateSummary || '' }, `${row.costEstimated ? '~' : ''}${formatMoney(row.cost, 4, curSym)}`),
          h('td', null, formatCommaInt(row.input)),
          h('td', null, formatCommaInt(row.output)),
          h('td', null, formatCompactNum(row.cacheRead)),
          !state.usageReqCompactCols ? h('td', null, row.tokPerSec > 0 ? `≈${Math.round(row.tokPerSec)} tok/s` : '—') : null,
          !state.usageReqCompactCols ? h('td', null, row.ttftSec > 0 ? `≈${row.ttftSec.toFixed(1)}s` : '—') : null,
        )
      }),
    ),
  ),
)
}
