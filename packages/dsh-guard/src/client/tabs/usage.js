import { BoundaryDisclosure } from '../components/common.js'
import { h } from '../react-runtime.js'
import { fetchUsage, runUsageCalc, saveUsagePricingPatch } from '../runtime/api-usage.js'
import { patch } from '../runtime/store.js'
import { renderUsageCost } from './usage-cost.js'
import { renderUsageOverview } from './usage-overview.js'
import { renderUsagePricing } from './usage-pricing.js'
import { renderUsageRequests } from './usage-requests.js'

export function renderUsageTab(ctx) {
  const { state, t, isWin, installerUrl, releaseUrl, providers } = ctx
  const u = state.usageData
  const ov = (u && u.overview) || null
  const cs = (u && u.costSummary) || null
  const pCfg = state.usagePricingConfig || (u && u.pricing) || { currency: 'USD', usdToCnyRate: 7.2, peakPricingEnabled: true, useOfficialCny: true, providerMultipliers: {}, modelOverrides: {} }
  const curCode = pCfg.currency === 'CNY' ? 'CNY' : 'USD'
  const curSym = curCode === 'CNY' ? '¥' : '$'
  const projectsList = (u && Array.isArray(u.projects) && u.projects) || []
  const heatmapCells = (u && Array.isArray(u.heatmap) && u.heatmap) || []
  const hourlySeries = (u && Array.isArray(u.hourlySeries) && u.hourlySeries) || []
  const series =
    state.usageChartGrain === 'daily'
      ? (u && Array.isArray(u.dailySeries) && u.dailySeries) || []
      : (u && Array.isArray(u.hourlySeries) && u.hourlySeries) || []
  const metricKey = state.usageCostMetric || 'cost'
  const metricVal = (pt) => {
    if (metricKey === 'requests') return Number(pt.requests || 0)
    if (metricKey === 'tokens') return Number(pt.realConsumedTokens || 0)
    if (metricKey === 'cache') return Number(pt.cacheHitRate || 0)
    return Number(pt.cost || 0)
  }
  const metricLabelText =
    metricKey === 'requests'
      ? t.usageTotalReqs
      : metricKey === 'tokens'
        ? t.usageRealTokens
        : metricKey === 'cache'
          ? t.usageCacheHit
          : t.usageTotalCost
  const grainLabelText = state.usageChartGrain === 'daily' ? t.usageGrainDaily : t.usageGrainHourly
  const maxBarVal = series.reduce((mx, pt) => Math.max(mx, metricVal(pt)), 0)
  const yMax = metricKey === 'cache' ? 100 : maxBarVal > 0 ? maxBarVal : 1
  const costModeBadge = pCfg.peakPricingEnabled !== false ? t.usageCostPeakAware : t.usageCostFlat
  const reqLogsAll = (u && Array.isArray(u.recentRequests) && u.recentRequests) || []
  const reqPageData = state.usageReqData || {
    total: reqLogsAll.length,
    okCount: reqLogsAll.length,
    errorCount: 0,
    page: 1,
    totalPages: 1,
    providers: [],
    models: [],
    items: reqLogsAll.slice(0, 25),
  }
  const reqItems = Array.isArray(reqPageData.items) ? reqPageData.items : []
  const provRows = (u && Array.isArray(u.providers) && u.providers) || []
  const modelRows = (u && Array.isArray(u.models) && u.models) || []
  const filteredLogs = state.usageProviderFilter
    ? reqLogsAll.filter((r) => r.provider === state.usageProviderFilter)
    : reqLogsAll
  const totalDisplayCost = cs
    ? cs.displayTotalCost !== undefined
      ? cs.displayTotalCost
      : cs.totalCostUsd
    : 0
  const subCtx = {
    state,
    t,
    u,
    ov,
    cs,
    pCfg,
    curCode,
    curSym,
    projectsList,
    heatmapCells,
    hourlySeries,
    series,
    metricKey,
    metricVal,
    metricLabelText,
    grainLabelText,
    yMax,
    costModeBadge,
    reqLogsAll,
    reqPageData,
    reqItems,
    provRows,
    modelRows,
    filteredLogs,
    totalDisplayCost,
    providers,
    usageHoverText: state.usageHoverText,
  }

  return h(
    'div',
    { className: 'dshg-tab-body' },
h(
  'div',
  { className: 'dshg-toolbar' },
  h(
    'div',
    { className: 'dshg-seg-2' },
    ...[
      ['overview', t.usageSubOverview],
      ['requests', t.usageSubRequests],
      ['cost', t.usageSubCost],
      ['pricing', t.usageSubPricing],
    ].map(([id, label]) =>
      h(
        'button',
        {
          key: id,
          type: 'button',
          className: 'dshg-seg-btn',
          'data-active': state.usageSubTab === id ? 'true' : 'false',
          onClick: () => {
            patch({ usageSubTab: id })
            if (id === 'pricing' && !state.usageCalcResult) runUsageCalc()
          },
        },
        label,
      ),
    ),
  ),
  h(
    'div',
    { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
    h(
      'div',
      { className: 'dshg-seg-2' },
      ...[
        ['USD', '$ USD'],
        ['CNY', '¥ CNY'],
      ].map(([cCode, cLbl]) =>
        h(
          'button',
          {
            key: cCode,
            type: 'button',
            className: 'dshg-seg-btn',
            'data-active': curCode === cCode ? 'true' : 'false',
            disabled: Boolean(state.busyKey),
            onClick: () => {
              if (curCode !== cCode) saveUsagePricingPatch({ currency: cCode })
            },
          },
          cLbl,
        ),
      ),
    ),
    h(
      'select',
      {
        className: 'dshg-select',
        value: state.usageProject || '',
        onChange: (e) => fetchUsage(state.usageRange, e.target.value, false),
      },
      h('option', { value: '' }, t.usageAllProjects),
      ...projectsList.map((pr) =>
        h('option', { key: pr.name, value: pr.name }, `${pr.name} (${pr.count})`),
      ),
    ),
    h(
      'div',
      { className: 'dshg-seg-2' },
      ...[
        ['all', t.usageRangeAll],
        ['30d', t.usageRange30d],
        ['7d', t.usageRange7d],
        ['24h', t.usageRange24h],
      ].map(([rId, rLabel]) =>
        h(
          'button',
          {
            key: rId,
            type: 'button',
            className: 'dshg-seg-btn',
            'data-active': state.usageRange === rId ? 'true' : 'false',
            onClick: () => fetchUsage(rId, state.usageProject, false),
          },
          rLabel,
        ),
      ),
    ),
  ),
),

!u && state.busyKey === 'load-usage'
  ? h('div', { className: 'dshg-card', style: { fontSize: 12, color: 'var(--dshg-text-2)' } }, t.usageLoading)
  : null,
    u && state.usageSubTab === 'overview' ? renderUsageOverview(subCtx) : null,
    u && state.usageSubTab === 'requests' ? renderUsageRequests(subCtx) : null,
    u && state.usageSubTab === 'cost' ? renderUsageCost(subCtx) : null,
    state.usageSubTab === 'pricing' ? renderUsagePricing(subCtx) : null,
h(BoundaryDisclosure, {
  summary: t.usageBoundarySummary,
  p1: t.usageBoundaryP1,
  p2: t.usageBoundaryP2,
  isWin,
  installerUrl,
  releaseUrl,
  t,
}),
  )
}
