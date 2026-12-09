import { h } from '../react-runtime.js'
import {
  formatCommaInt,
  formatCompactNum,
  formatMoney,
  formatTimeShort,
} from '../runtime/formatters.js'
import { patch } from '../runtime/store.js'

function localDayKeyFromMs(ms) {
  if (!ms) return ''
  const d = new Date(ms)
  if (Number.isNaN(d.getTime())) return ''
  const y = d.getFullYear()
  const m = String(d.getMonth() + 1).padStart(2, '0')
  const day = String(d.getDate()).padStart(2, '0')
  return `${y}-${m}-${day}`
}

function localHourKeyFromMs(ms) {
  const day = localDayKeyFromMs(ms)
  if (!day) return ''
  const d = new Date(ms)
  const hh = String(d.getHours()).padStart(2, '0')
  return `${day} ${hh}:00`
}

function buildDistBuckets(grain, heatmapCells, hourlySeries) {
  if (grain === '24h') {
    const src = (hourlySeries || []).slice(-24)
    return src.map((pt) => ({
      key: String(pt.key || pt.label || ''),
      label: String(pt.label || ''),
      title: String(pt.key || pt.label || ''),
      matchMode: 'hour',
      startDate: '',
      endDate: '',
      tokens: Number(pt.tokens || 0),
      cost: Number(pt.cost || 0),
      requests: Number(pt.requests || 0),
      input: Number(pt.input !== undefined ? pt.input : pt.uncachedInput || 0),
      output: Number(pt.output || 0),
      cacheRead: Number(pt.cacheRead || 0),
      cacheWrite: Number(pt.cacheWrite || 0),
    }))
  }

  if (grain === '7d' || grain === '30d') {
    const sliceCount = grain === '7d' ? 7 : 30
    const src = (heatmapCells || []).slice(-sliceCount)
    return src.map((c) => {
      const dk = String(c.date || '')
      return {
        key: dk,
        label: dk.length >= 10 ? dk.slice(5) : String(c.label || ''),
        title: String(c.label || dk),
        matchMode: 'day',
        startDate: dk,
        endDate: dk,
        tokens: Number(c.tokens || 0),
        cost: Number(c.cost || 0),
        requests: Number(c.requests || 0),
        input: Number(c.input || 0),
        output: Number(c.output || 0),
        cacheRead: Number(c.cacheRead || 0),
        cacheWrite: Number(c.cacheWrite || 0),
      }
    })
  }

  // 12w: group recent 84 days from tail in 7-day chunks so final week ends on today
  const recent84 = (heatmapCells || []).slice(-84)
  const weeks = []
  for (let end = recent84.length; end > 0; end -= 7) {
    const start = Math.max(0, end - 7)
    const chunk = recent84.slice(start, end)
    if (chunk.length === 0) continue
    const first = chunk[0]
    const last = chunk[chunk.length - 1]
    const sDate = String(first.date || '')
    const eDate = String(last.date || '')
    let tokens = 0
    let cost = 0
    let requests = 0
    let input = 0
    let output = 0
    let cacheRead = 0
    let cacheWrite = 0
    for (const c of chunk) {
      tokens += Number(c.tokens || 0)
      cost += Number(c.cost || 0)
      requests += Number(c.requests || 0)
      input += Number(c.input || 0)
      output += Number(c.output || 0)
      cacheRead += Number(c.cacheRead || 0)
      cacheWrite += Number(c.cacheWrite || 0)
    }
    weeks.unshift({
      key: `${sDate}..${eDate}`,
      label: sDate.length >= 10 ? sDate.slice(5) : String(first.label || ''),
      title: sDate === eDate ? String(first.label || sDate) : `${first.label || sDate} ~ ${last.label || eDate}`,
      matchMode: 'week',
      startDate: sDate,
      endDate: eDate,
      tokens,
      cost,
      requests,
      input,
      output,
      cacheRead,
      cacheWrite,
    })
  }
  return weeks
}

function getBucketVal(b, metric) {
  if (!b) return 0
  if (metric === 'cost') return Number(b.cost || 0)
  if (metric === 'requests') return Number(b.requests || 0)
  return Number(b.tokens || 0)
}

function formatMetricVal(val, metric, curSym) {
  if (metric === 'cost') return formatMoney(val, val > 0 && val < 0.01 ? 4 : 2, curSym)
  if (metric === 'requests') return formatCommaInt(val)
  return formatCompactNum(val)
}

function formatBucketReadout(b, metric, curSym) {
  const primary =
    metric === 'cost'
      ? formatMoney(b.cost, 4, curSym)
      : metric === 'requests'
        ? `${formatCommaInt(b.requests)} reqs`
        : `${formatCompactNum(b.tokens)} Token`
  const secondary =
    metric === 'cost'
      ? `${formatCompactNum(b.tokens)} Token · ${formatCommaInt(b.requests)} reqs`
      : `${formatMoney(b.cost, 4, curSym)} · ${formatCommaInt(b.requests)} reqs`
  return `${b.title} — ${primary} (${secondary})`
}

function filterRequestsForBucket(bucket, reqLogsAll) {
  if (!bucket || !Array.isArray(reqLogsAll) || reqLogsAll.length === 0) return []
  return reqLogsAll.filter((r) => {
    const at = Number(r.at || 0)
    if (!at) return false
    if (bucket.matchMode === 'hour') return localHourKeyFromMs(at) === bucket.key
    const dk = localDayKeyFromMs(at)
    if (bucket.matchMode === 'day') return dk === bucket.key
    if (bucket.matchMode === 'week') return dk >= bucket.startDate && dk <= bucket.endDate
    return false
  })
}

function deriveTopModelsForBucket(matchingReqs, modelRows) {
  if (matchingReqs.length > 0) {
    const map = new Map()
    for (const r of matchingReqs) {
      const m = String(r.model || 'unknown')
      const prev = map.get(m) || { model: m, totalTokens: 0, cost: 0, requests: 0 }
      prev.totalTokens +=
        Number(r.input || 0) + Number(r.output || 0) + Number(r.cacheRead || 0) + Number(r.cacheWrite || 0)
      prev.cost += Number(r.cost || 0)
      prev.requests += 1
      map.set(m, prev)
    }
    return {
      isPeriodExact: true,
      items: Array.from(map.values())
        .sort((a, b) => b.totalTokens - a.totalTokens || b.requests - a.requests)
        .slice(0, 4),
    }
  }
  return {
    isPeriodExact: false,
    items: (modelRows || []).slice(0, 4).map((m) => ({
      model: m.model,
      totalTokens: Number(m.totalTokens || 0),
      cost: Number(m.cost || 0),
      requests: Number(m.requests || 0),
    })),
  }
}

export function renderUsageOverview(ctx) {
  const {
    state,
    t,
    u,
    ov,
    pCfg,
    curSym,
    heatmapCells,
    hourlySeries,
    reqLogsAll,
    modelRows,
    totalDisplayCost,
  } = ctx
  if (!ov) return null

  const distMetric = state.usageDistMetric || 'tokens'
  const distGrain = state.usageDistGrain || '30d'
  const buckets = buildDistBuckets(distGrain, heatmapCells, hourlySeries)
  const metricValues = buckets.map((b) => getBucketVal(b, distMetric))
  const maxVal = metricValues.reduce((mx, v) => Math.max(mx, v), 0)
  const sumVisible = metricValues.reduce((acc, v) => acc + v, 0)

  const selIdx = state.usageSelectedBarKey
    ? buckets.findIndex((b) => b.key === state.usageSelectedBarKey)
    : -1
  const selectedBucket = selIdx >= 0 ? buckets[selIdx] : null

  const csCache = (u && u.cacheStats) || {
    scannedFiles: 0,
    cacheHits: 0,
    excludedImportedSessions: 0,
  }

  const xLabelLeft = buckets.length > 0 ? buckets[0].label : '--'
  const xLabelMid = buckets.length > 2 ? buckets[Math.floor(buckets.length / 2)].label : ''
  const xLabelRight = buckets.length > 1 ? buckets[buckets.length - 1].label : ''

  const readoutText =
    state.usageDistHoverText ||
    (selectedBucket ? formatBucketReadout(selectedBucket, distMetric, curSym) : t.usageDistHint)

  let drawerNode = null
  if (selectedBucket) {
    const b = selectedBucket
    const bDenom = b.input + b.cacheRead
    const bCacheRate = bDenom > 0 ? (b.cacheRead / bDenom) * 100 : 0
    const bVal = getBucketVal(b, distMetric)
    const sharePct = sumVisible > 0 ? ((bVal / sumVisible) * 100).toFixed(1) : '0.0'

    const partSum = b.input + b.output + b.cacheRead + b.cacheWrite
    const parts = [
      { key: 'in', label: t.usageDistIn, val: b.input, color: '#38bdf8' },
      { key: 'out', label: t.usageDistOut, val: b.output, color: '#818cf8' },
      { key: 'cr', label: t.usageDistCacheRead, val: b.cacheRead, color: '#34d399' },
      { key: 'cw', label: t.usageDistCacheWrite, val: b.cacheWrite, color: '#fbbf24' },
    ]

    let drillNode = null
    if (state.usageBarDrillOpen) {
      const matchingReqs = filterRequestsForBucket(b, reqLogsAll)
      const topModelInfo = deriveTopModelsForBucket(matchingReqs, modelRows)
      const latest5 = matchingReqs.slice(0, 5)

      drillNode = h(
        'div',
        { className: 'dshg-drill-box' },
        h(
          'div',
          { className: 'dshg-drill-cols' },
          h(
            'div',
            { className: 'dshg-drill-pane' },
            h(
              'div',
              { className: 'dshg-sec-head', style: { marginBottom: 2 } },
              h('span', { style: { fontSize: 11.5 } }, t.usageDistTopModels),
              !topModelInfo.isPeriodExact
                ? h('span', { style: { fontSize: 10, color: 'var(--dshg-text-3)', fontWeight: 400 } }, '*')
                : null,
            ),
            topModelInfo.items.length === 0
              ? h('div', { className: 'dshg-sec-sub' }, t.usageDistNoData)
              : h(
                  'div',
                  { className: 'dshg-col', style: { gap: 2 } },
                  ...topModelInfo.items.map((m) =>
                    h(
                      'div',
                      { key: m.model, className: 'dshg-drill-row' },
                      h('span', { className: 'dshg-mono', style: { overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' } }, m.model),
                      h(
                        'span',
                        { style: { color: 'var(--dshg-text-2)', flexShrink: 0 } },
                        `${formatCompactNum(m.totalTokens)} · ${formatMoney(m.cost, 3, curSym)}`,
                      ),
                    ),
                  ),
                ),
            !topModelInfo.isPeriodExact && topModelInfo.items.length > 0
              ? h('div', { style: { fontSize: 10, color: 'var(--dshg-text-3)', marginTop: 2 } }, t.usageDistReqScopeNote)
              : null,
          ),
          h(
            'div',
            { className: 'dshg-drill-pane' },
            h(
              'div',
              { className: 'dshg-sec-head', style: { marginBottom: 2 } },
              h('span', { style: { fontSize: 11.5 } }, t.usageDistRecentReqs),
              h('span', { className: 'dshg-pill' }, String(matchingReqs.length)),
            ),
            latest5.length === 0
              ? h('div', { className: 'dshg-sec-sub' }, t.usageDistNoReqSamples)
              : h(
                  'div',
                  { className: 'dshg-col', style: { gap: 2 } },
                  ...latest5.map((r, rIdx) =>
                    h(
                      'div',
                      { key: `${r.id || rIdx}-${r.at}`, className: 'dshg-drill-row' },
                      h(
                        'span',
                        { className: 'dshg-mono', style: { overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' } },
                        `${formatTimeShort(r.at)} · ${r.model}`,
                      ),
                      h(
                        'span',
                        { style: { color: 'var(--dshg-text-2)', flexShrink: 0 } },
                        `${formatMoney(r.cost, 4, curSym)}`,
                      ),
                    ),
                  ),
                ),
          ),
        ),
        h(
          'div',
          { style: { display: 'flex', justifyContent: 'flex-end' } },
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-mini-btn',
              onClick: () => patch({ usageSubTab: 'requests', usageLogTab: 'requests', usageReqPage: 1 }),
            },
            t.usageDistViewAllLogs,
          ),
        ),
      )
    }

    drawerNode = h(
      'div',
      { className: 'dshg-dist-drawer' },
      h(
        'div',
        { className: 'dshg-dist-drawer-hd' },
        h(
          'div',
          { className: 'dshg-dist-drawer-title' },
          h('span', null, b.title),
          h('span', { className: 'dshg-pill' }, t.usageDistSharePct(sharePct)),
        ),
        h(
          'div',
          { className: 'dshg-dist-drawer-nav' },
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-mini-btn',
              disabled: selIdx <= 0,
              title: t.usageDistPrevBar,
              onClick: () => {
                if (selIdx > 0) patch({ usageSelectedBarKey: buckets[selIdx - 1].key })
              },
            },
            '←',
          ),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-mini-btn',
              disabled: selIdx >= buckets.length - 1,
              title: t.usageDistNextBar,
              onClick: () => {
                if (selIdx < buckets.length - 1) patch({ usageSelectedBarKey: buckets[selIdx + 1].key })
              },
            },
            '→',
          ),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-mini-btn',
              title: t.usageDistCloseBar,
              onClick: () => patch({ usageSelectedBarKey: '', usageBarDrillOpen: false }),
            },
            `× ${t.usageDistCloseBar}`,
          ),
        ),
      ),

      h(
        'div',
        { className: 'dshg-dist-mini-grid' },
        h(
          'div',
          { className: 'dshg-dist-mini-cell' },
          h('span', { className: 'dshg-usage-kpi-label' }, t.usageDistPeriodTokens),
          h('strong', { style: { fontSize: 13.5 } }, formatCompactNum(b.tokens)),
        ),
        h(
          'div',
          { className: 'dshg-dist-mini-cell' },
          h('span', { className: 'dshg-usage-kpi-label' }, t.usageDistPeriodCost),
          h('strong', { style: { fontSize: 13.5 } }, formatMoney(b.cost, 4, curSym)),
        ),
        h(
          'div',
          { className: 'dshg-dist-mini-cell' },
          h('span', { className: 'dshg-usage-kpi-label' }, t.usageDistPeriodReqs),
          h('strong', { style: { fontSize: 13.5 } }, formatCommaInt(b.requests)),
        ),
        h(
          'div',
          { className: 'dshg-dist-mini-cell' },
          h('span', { className: 'dshg-usage-kpi-label' }, t.usageDistPeriodCache),
          h('strong', { style: { fontSize: 13.5 } }, `${bCacheRate.toFixed(1)}%`),
        ),
      ),

      h(
        'div',
        { className: 'dshg-col', style: { gap: 5 } },
        h('div', { style: { fontSize: 11, color: 'var(--dshg-text-2)', fontWeight: 500 } }, t.usageDistBreakdownTitle),
        h(
          'div',
          { className: 'dshg-stack-track' },
          ...parts.map((p) => {
            const pct = partSum > 0 ? (p.val / partSum) * 100 : 0
            return h('div', {
              key: p.key,
              className: 'dshg-stack-seg',
              style: { width: `${pct.toFixed(2)}%`, background: p.color },
              title: `${p.label}: ${formatCommaInt(p.val)} (${pct.toFixed(1)}%)`,
            })
          }),
        ),
        h(
          'div',
          { className: 'dshg-stack-legend' },
          ...parts.map((p) => {
            const pct = partSum > 0 ? ((p.val / partSum) * 100).toFixed(1) : '0.0'
            return h(
              'span',
              { key: p.key, className: 'dshg-stack-item' },
              h('span', { className: 'dshg-stack-dot', style: { background: p.color } }),
              `${p.label} ${formatCompactNum(p.val)} (${pct}%)`,
            )
          }),
        ),
      ),

      h(
        'button',
        {
          type: 'button',
          className: 'dshg-drill-toggle',
          onClick: () => patch({ usageBarDrillOpen: !state.usageBarDrillOpen }),
        },
        state.usageBarDrillOpen ? t.usageDistDrillClose : t.usageDistDrillOpen,
      ),

      drillNode,
    )
  }

  return h(
    'div',
    { className: 'dshg-tab-body' },
    // L0: 4 Interactive KPI cards
    h(
      'div',
      { className: 'dshg-usage-grid4' },
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-cost-kpi',
          'data-active': String(distMetric === 'tokens'),
          title: t.usageDistClickSwitchTokens,
          onClick: () => patch({ usageDistMetric: 'tokens' }),
        },
        h('span', { className: 'dshg-usage-kpi-label' }, t.usageTotalTokens),
        h('span', { className: 'dshg-usage-kpi-val' }, formatCompactNum(ov.totalTokens)),
        h('span', { className: 'dshg-usage-kpi-sub' }, t.usageSessionSplit(ov.mainPct, ov.subagentPct)),
      ),
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-cost-kpi',
          'data-active': String(distMetric === 'cost'),
          title: t.usageDistClickSwitchCost,
          onClick: () => patch({ usageDistMetric: 'cost' }),
        },
        h('span', { className: 'dshg-usage-kpi-label' }, t.usageTotalCost),
        h('span', { className: 'dshg-usage-kpi-val' }, formatMoney(totalDisplayCost, 2, curSym)),
        h(
          'span',
          { className: 'dshg-usage-kpi-sub' },
          pCfg.peakPricingEnabled !== false ? t.usageCostPeakAware : t.usageCostFlat,
        ),
      ),
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-cost-kpi',
          'data-active': String(distMetric === 'requests'),
          title: t.usageDistClickSwitchReqs,
          onClick: () => patch({ usageDistMetric: 'requests' }),
        },
        h('span', { className: 'dshg-usage-kpi-label' }, t.usageTotalReqs),
        h('span', { className: 'dshg-usage-kpi-val' }, formatCommaInt(ov.messages)),
        h(
          'span',
          { className: 'dshg-usage-kpi-sub' },
          `${t.usageSessions}: ${formatCommaInt(ov.sessions)} · ${t.usageActiveDays}: ${formatCommaInt(ov.activeDays)}`,
        ),
      ),
      h(
        'div',
        { className: 'dshg-usage-kpi' },
        h('span', { className: 'dshg-usage-kpi-label' }, t.usageCacheHit),
        h('span', { className: 'dshg-usage-kpi-val' }, `${Number(ov.cacheHitRate || 0).toFixed(1)}%`),
        h(
          'span',
          { className: 'dshg-usage-kpi-sub', title: ov.topModel || '' },
          `${t.usageTopModel}: ${ov.topModel || '—'}`,
        ),
      ),
    ),

    // L0 + L1 + L2: Interactive Bar Distribution Card
    h(
      'div',
      { className: 'dshg-card' },
      h(
        'div',
        { className: 'dshg-sec-head' },
        h('span', null, t.usageDistTitle),
        h('span', { className: 'dshg-pill' }, readoutText),
      ),

      h(
        'div',
        { className: 'dshg-dist-controls' },
        h(
          'div',
          { className: 'dshg-seg-2' },
          ...[
            ['tokens', t.usageDistMetricTokens],
            ['cost', t.usageDistMetricCost],
            ['requests', t.usageDistMetricRequests],
          ].map(([mId, mLabel]) =>
            h(
              'button',
              {
                key: mId,
                type: 'button',
                className: 'dshg-seg-btn',
                'data-active': String(distMetric === mId),
                onClick: () => patch({ usageDistMetric: mId }),
              },
              mLabel,
            ),
          ),
        ),
        h(
          'div',
          { className: 'dshg-seg-2' },
          ...[
            ['24h', t.usageDistGrain24h],
            ['7d', t.usageDistGrain7d],
            ['30d', t.usageDistGrain30d],
            ['12w', t.usageDistGrain12w],
          ].map(([gId, gLabel]) =>
            h(
              'button',
              {
                key: gId,
                type: 'button',
                className: 'dshg-seg-btn',
                'data-active': String(distGrain === gId),
                onClick: () =>
                  patch({
                    usageDistGrain: gId,
                    usageSelectedBarKey: '',
                    usageBarDrillOpen: false,
                    usageDistHoverText: '',
                  }),
              },
              gLabel,
            ),
          ),
        ),
      ),

      h(
        'div',
        { className: 'dshg-dist-plot' },
        h(
          'div',
          { className: 'dshg-chart-yaxis' },
          h('span', null, formatMetricVal(maxVal, distMetric, curSym)),
          h('span', null, formatMetricVal(maxVal * 0.5, distMetric, curSym)),
          h('span', null, formatMetricVal(0, distMetric, curSym)),
        ),
        h(
          'div',
          {
            className: 'dshg-dist-bars',
            'data-has-selected': String(Boolean(selectedBucket)),
            onMouseLeave: () => patch({ usageDistHoverText: '' }),
          },
          ...buckets.map((b) => {
            const v = getBucketVal(b, distMetric)
            const empty = v <= 0 || maxVal <= 0
            const heightPct = empty ? 3 : Math.max(6, Math.round((v / maxVal) * 100))
            const isSel = selectedBucket && selectedBucket.key === b.key
            const hoverLabel = formatBucketReadout(b, distMetric, curSym)
            return h(
              'button',
              {
                key: b.key,
                type: 'button',
                className: 'dshg-dist-col',
                'data-selected': String(Boolean(isSel)),
                title: hoverLabel,
                onMouseEnter: () => patch({ usageDistHoverText: hoverLabel }),
                onClick: () =>
                  patch({
                    usageSelectedBarKey: isSel ? '' : b.key,
                    usageBarDrillOpen: isSel ? false : state.usageBarDrillOpen,
                  }),
              },
              h('div', {
                className: 'dshg-dist-bar',
                'data-metric': distMetric,
                'data-empty': String(empty),
                style: { height: `${heightPct}%` },
              }),
            )
          }),
        ),
      ),

      h(
        'div',
        { className: 'dshg-dist-x' },
        h('span', null, xLabelLeft),
        xLabelMid ? h('span', null, xLabelMid) : null,
        xLabelRight ? h('span', null, xLabelRight) : null,
      ),

      drawerNode || h('div', { className: 'dshg-dist-hint' }, t.usageDistClickHint),

      // L3 Footer: Scope disclosure
      h(
        'div',
        { className: 'dshg-scope-row' },
        h('span', { className: 'dshg-sec-sub' }, t.usageFootnote),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-scope-btn',
            onClick: () => patch({ usageScopeOpen: !state.usageScopeOpen }),
          },
          state.usageScopeOpen ? t.usageDistScopeBtnOpen : t.usageDistScopeBtn,
        ),
      ),
      state.usageScopeOpen
        ? h(
            'div',
            { className: 'dshg-scope-panel' },
            t.usageDistScopeText(
              csCache.scannedFiles || 0,
              csCache.cacheHits || 0,
              csCache.excludedImportedSessions || 0,
            ),
          )
        : null,
    ),
  )
}
