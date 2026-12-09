import { h } from '../react-runtime.js'
import { formatCommaInt, formatCompactNum, formatMoney } from '../runtime/formatters.js'
import { patch } from '../runtime/store.js'
import { formatMetricTick, renderReqTable } from './usage-shared.js'

export function renderUsageCost(ctx) {
  const {
    state,
    t,
    u,
    cs,
    curSym,
    totalDisplayCost,
    costModeBadge,
    metricKey,
    metricVal,
    metricLabelText,
    grainLabelText,
    series,
    yMax,
    reqLogsAll,
    provRows,
    modelRows,
    filteredLogs,
  } = ctx
  if (!cs) return null
  return h(
    'div',
    { className: 'dshg-tab-body' },
    h(
      'div',
      { className: 'dshg-usage-grid4' },
      ...[
        ['cost', t.usageTotalCost, formatMoney(totalDisplayCost, 2, curSym), costModeBadge],
        ['requests', t.usageTotalReqs, formatCommaInt(cs.totalRequests), null],
        ['tokens', t.usageRealTokens, formatCompactNum(cs.realConsumedTokens), null],
        ['cache', t.usageCacheHit, `${Number(cs.cacheHitRate || 0).toFixed(1)}%`, t.usageLocalOnly],
      ].map(([kId, kLabel, kVal, kSub]) =>
        h(
          'button',
          {
            key: kId,
            type: 'button',
            className: 'dshg-cost-kpi',
            'data-active': state.usageCostMetric === kId ? 'true' : 'false',
            onClick: () => patch({ usageCostMetric: kId, usageBarHoverText: '' }),
          },
          h('span', { className: 'dshg-usage-kpi-label' }, kLabel),
          h('span', { className: 'dshg-usage-kpi-val' }, kVal),
          kSub ? h('span', { className: 'dshg-usage-kpi-sub' }, kSub) : null,
        ),
      ),
    ),

    h(
      'div',
      { className: 'dshg-card' },
      h(
        'div',
        { className: 'dshg-sec-head' },
        h('span', null, t.usageChartTitle(metricLabelText, grainLabelText)),
        h(
          'div',
          { className: 'dshg-actions' },
          state.usageBarHoverText ? h('span', { className: 'dshg-pill' }, state.usageBarHoverText) : null,
          h(
            'div',
            { className: 'dshg-seg-2' },
            ...[
              ['hourly', t.usageGrainHourly],
              ['daily', t.usageGrainDaily],
            ].map(([gId, gLabel]) =>
              h(
                'button',
                {
                  key: gId,
                  type: 'button',
                  className: 'dshg-seg-btn',
                  'data-active': state.usageChartGrain === gId ? 'true' : 'false',
                  onClick: () => patch({ usageChartGrain: gId, usageBarHoverText: '' }),
                },
                gLabel,
              ),
            ),
          ),
        ),
      ),
      series.length > 0
        ? h(
            'div',
            { className: 'dshg-chart-area' },
            h(
              'div',
              { className: 'dshg-chart-yaxis' },
              h('span', null, formatMetricTick(metricKey, curSym, yMax)),
              h('span', null, formatMetricTick(metricKey, curSym, yMax / 2)),
              h('span', null, formatMetricTick(metricKey, curSym, 0)),
            ),
            h(
              'div',
              { className: 'dshg-chart-bars' },
              ...series.map((pt) => {
                const val = metricVal(pt)
                const pct = val > 0 ? Math.max(4, Math.min(100, Math.round((val / yMax) * 100))) : 0
                const hoverTip = `${pt.label} · ${formatMetricTick(metricKey, curSym, val)}`
                return h(
                  'div',
                  {
                    key: pt.key,
                    className: 'dshg-chart-col',
                    title: hoverTip,
                    onMouseEnter: () => patch({ usageBarHoverText: hoverTip }),
                    onClick: () => patch({ usageBarHoverText: hoverTip }),
                  },
                  val > 0
                    ? h('div', {
                        className: 'dshg-chart-bar',
                        style: { height: `${pct}%` },
                      })
                    : null,
                )
              }),
            ),
          )
        : h('div', { className: 'dshg-sec-sub' }, t.usageEmpty),
      series.length > 0
        ? h(
            'div',
            { className: 'dshg-chart-x' },
            ...[
              series[0]?.label || '',
              series[Math.floor(series.length * 0.25)]?.label || '',
              series[Math.floor(series.length * 0.5)]?.label || '',
              series[Math.floor(series.length * 0.75)]?.label || '',
              series[series.length - 1]?.label || '',
            ].map((lbl, idx) => h('span', { key: `${idx}-${lbl}` }, lbl)),
          )
        : null,
    ),

    h(
      'div',
      { className: 'dshg-card' },
      h(
        'div',
        { className: 'dshg-toolbar' },
        h(
          'div',
          { className: 'dshg-seg-2' },
          ...[
            ['requests', t.usageTabRequests(u.requestLogTotal || filteredLogs.length)],
            ['providers', t.usageTabProviders(provRows.length)],
            ['models', t.usageTabModels(modelRows.length)],
          ].map(([ltId, ltLabel]) =>
            h(
              'button',
              {
                key: ltId,
                type: 'button',
                className: 'dshg-seg-btn',
                'data-active': state.usageLogTab === ltId ? 'true' : 'false',
                onClick: () => patch({ usageLogTab: ltId }),
              },
              ltLabel,
            ),
          ),
        ),
        state.usageLogTab === 'requests'
          ? h(
              'select',
              {
                className: 'dshg-select',
                value: state.usageProviderFilter || '',
                onChange: (e) => patch({ usageProviderFilter: e.target.value }),
              },
              h('option', { value: '' }, t.usageAllProviders),
              ...provRows.map((p) => h('option', { key: p.provider, value: p.provider }, p.provider)),
            )
          : null,
      ),
      state.usageLogTab === 'requests'
        ? filteredLogs.length > 0
          ? renderReqTable(ctx, filteredLogs.slice(0, 60), false)
          : h('div', { className: 'dshg-sec-sub' }, t.usageEmpty)
        : null,
      state.usageLogTab === 'providers'
        ? h(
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
                  h('th', null, t.usageColProvider),
                  h('th', null, t.usageColReqs),
                  h('th', null, t.usageColCost),
                  h('th', null, '倍率'),
                  h('th', null, t.usageColTotalTok),
                  h('th', null, t.usageColRealTok),
                  h('th', null, t.usageColCache),
                  h('th', null, t.usageColSpeed),
                  h('th', null, t.usageColTtft),
                ),
              ),
              h(
                'tbody',
                null,
                ...provRows.map((p) =>
                  h(
                    'tr',
                    { key: p.provider },
                    h('td', { style: { fontWeight: 600 } }, p.provider),
                    h('td', null, formatCommaInt(p.requests)),
                    h('td', null, formatMoney(p.cost, 2, curSym)),
                    h('td', null, `×${p.multiplier ?? 1}`),
                    h('td', null, formatCompactNum(p.totalTokens)),
                    h('td', null, formatCompactNum(p.realConsumedTokens)),
                    h('td', null, `${p.cacheHitRate}%`),
                    h('td', null, p.avgTokPerSec > 0 ? `≈${Math.round(p.avgTokPerSec)} tok/s` : '—'),
                    h('td', null, p.avgTtftSec > 0 ? `≈${p.avgTtftSec.toFixed(1)}s` : '—'),
                  ),
                ),
              ),
            ),
          )
        : null,
      state.usageLogTab === 'models'
        ? h(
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
                  h('th', null, t.usageColModel),
                  h('th', null, t.usageColProvider),
                  h('th', null, t.usageColShare),
                  h('th', null, t.usageColReqs),
                  h('th', null, t.usageColCost),
                  h('th', null, t.usageColTotalTok),
                  h('th', null, t.usageColCache),
                  h('th', null, t.usageColSpeed),
                  h('th', null, t.usageColTtft),
                ),
              ),
              h(
                'tbody',
                null,
                ...modelRows.map((m) =>
                  h(
                    'tr',
                    { key: m.model },
                    h('td', { style: { fontWeight: 600 } }, m.model),
                    h('td', null, m.provider),
                    h('td', null, `${m.sharePct}%`),
                    h('td', null, formatCommaInt(m.requests)),
                    h('td', null, formatMoney(m.cost, 2, curSym)),
                    h('td', null, formatCompactNum(m.totalTokens)),
                    h('td', null, `${m.cacheHitRate}%`),
                    h('td', null, m.avgTokPerSec > 0 ? `≈${Math.round(m.avgTokPerSec)} tok/s` : '—'),
                    h('td', null, m.avgTtftSec > 0 ? `≈${m.avgTtftSec.toFixed(1)}s` : '—'),
                  ),
                ),
              ),
            ),
          )
        : null,
    ),
  )
}
