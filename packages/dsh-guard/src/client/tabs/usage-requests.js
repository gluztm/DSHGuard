import { h } from '../react-runtime.js'
import { fetchUsageRequests } from '../runtime/api-usage.js'
import { formatCommaInt, formatMoney } from '../runtime/formatters.js'
import { patch } from '../runtime/store.js'
import { renderReqTable } from './usage-shared.js'

export function renderUsageRequests(ctx) {
  const { state, t, reqPageData, reqItems, provRows, curSym } = ctx
  return h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-toolbar' },
      h(
        'div',
        { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
        h('span', { className: 'dshg-pill' }, t.usageTabRequests(reqPageData.total || 0)),
        h('span', { className: 'dshg-pill', style: { color: '#10b981' } }, `200: ${formatCommaInt(reqPageData.okCount || 0)}`),
        h('span', { className: 'dshg-pill', style: { color: '#f59e0b' } }, `Retry/Err: ${formatCommaInt(reqPageData.errorCount || 0)}`),
      ),
      h(
        'span',
        { className: 'dshg-sec-sub' },
        t.usageClickRowHint,
      ),
    ),
    h(
      'div',
      { className: 'dshg-toolbar' },
      h(
        'select',
        {
          className: 'dshg-select',
          value: state.usageReqStatus || 'all',
          onChange: (e) => fetchUsageRequests({ status: e.target.value, page: 1 }),
        },
        h('option', { value: 'all' }, t.usageStatusAll),
        h('option', { value: 'ok' }, t.usageStatusOk),
        h('option', { value: 'error' }, t.usageStatusErr),
      ),
      h(
        'select',
        {
          className: 'dshg-select',
          value: state.usageReqProvider || '',
          onChange: (e) => fetchUsageRequests({ provider: e.target.value, page: 1 }),
        },
        h('option', { value: '' }, t.usageAllProviders),
        ...(reqPageData.providers || provRows.map((p) => p.provider)).map((pName) =>
          h('option', { key: pName, value: pName }, pName),
        ),
      ),
      h('input', {
        className: 'dshg-input',
        style: { flex: '1 1 130px', minWidth: 110 },
        placeholder: t.usageSearchPlaceholder,
        value: state.usageReqSearch || '',
        onChange: (e) => fetchUsageRequests({ search: e.target.value, page: 1 }),
      }),
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-btn dshg-btn-sm',
          onClick: () => patch({ usageReqCompactCols: !state.usageReqCompactCols }),
        },
        t.usageColsToggle(Boolean(state.usageReqCompactCols)),
      ),
    ),
    reqItems.length > 0 ? renderReqTable(ctx, reqItems, true) : h('div', { className: 'dshg-sec-sub' }, t.usageEmpty),
    state.usageSelectedReq
      ? h(
          'div',
          { className: 'dshg-req-detail' },
          h(
            'div',
            { className: 'dshg-row' },
            h('strong', null, `${state.usageSelectedReq.source} · ${state.usageSelectedReq.provider}/${state.usageSelectedReq.model}`),
            h('span', { className: 'dshg-pill' }, `${state.usageSelectedReq.tierLabel || '标准'} · ×${state.usageSelectedReq.multiplier ?? 1}`),
          ),
          h(
            'div',
            { className: 'dshg-sec-sub' },
            `项目: ${state.usageSelectedReq.project || '未分类'} · 状态: ${state.usageSelectedReq.statusCode || state.usageSelectedReq.errorCode} · USD: $${Number(state.usageSelectedReq.costUsd || 0).toFixed(6)} · CNY: ¥${Number(state.usageSelectedReq.costCny || 0).toFixed(6)}`,
          ),
          state.usageSelectedReq.breakdown
            ? h(
                'div',
                { className: 'dshg-sec-sub' },
                `公式明细(${curSym}/1M): 新增输入 ${formatCommaInt(state.usageSelectedReq.input)} (${formatMoney(state.usageSelectedReq.breakdown.inputCost, 5, curSym)}) + 输出 ${formatCommaInt(state.usageSelectedReq.output)} (${formatMoney(state.usageSelectedReq.breakdown.outputCost, 5, curSym)}) + 缓存命中 ${formatCommaInt(state.usageSelectedReq.cacheRead)} (${formatMoney(state.usageSelectedReq.breakdown.cacheReadCost, 5, curSym)}) + 缓存写 ${formatCommaInt(state.usageSelectedReq.cacheWrite)} (${formatMoney(state.usageSelectedReq.breakdown.cacheWriteCost, 5, curSym)}) · 缓存省 ${formatMoney(state.usageSelectedReq.breakdown.cacheSaved, 4, curSym)}`,
              )
            : null,
        )
      : null,
    h(
      'div',
      { className: 'dshg-toolbar' },
      h('span', { className: 'dshg-sec-sub' }, t.usagePageInfo(reqPageData.page || 1, reqPageData.totalPages || 1, reqPageData.total || 0)),
      h(
        'div',
        { className: 'dshg-actions' },
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            disabled: (reqPageData.page || 1) <= 1,
            onClick: () => fetchUsageRequests({ page: Math.max(1, (reqPageData.page || 1) - 1) }),
          },
          t.usagePrevPage,
        ),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            disabled: (reqPageData.page || 1) >= (reqPageData.totalPages || 1),
            onClick: () => fetchUsageRequests({ page: (reqPageData.page || 1) + 1 }),
          },
          t.usageNextPage,
        ),
      ),
    ),
  )
}
