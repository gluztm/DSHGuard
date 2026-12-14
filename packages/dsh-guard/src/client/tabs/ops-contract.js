import { translateContractOp, translateContractPlanStatus, translateSceneMeta, translateTicketCategory, translateTicketPriority, translateTicketStatus } from '../i18n/index.js'
import { h } from '../react-runtime.js'
import { postAction } from '../runtime/api-core.js'
import { approveContractPlanAction, cancelContractPlanAction, createContractPlanAction, createContractTicketAction, syncSummaryProjection, updateContractTicketAction } from '../runtime/api-ops.js'
import { formatTimeShort } from '../runtime/formatters.js'
import { patch } from '../runtime/store.js'

export function renderOpsContractCard(ctx) {
  const { state, t, data, guard, isWin, activeProfile, profileLabel, providers, scenesList } = ctx
  return   (() => {
    const plansList = Array.isArray(state.plansData && state.plansData.plans) ? state.plansData.plans : []
    const ticketsList = Array.isArray(state.ticketsData && state.ticketsData.tickets) ? state.ticketsData.tickets : []
    const ticketSuggs = Array.isArray(state.ticketsData && state.ticketsData.suggestions) ? state.ticketsData.suggestions : []
    const pendingCount = (state.plansData && state.plansData.counts && state.plansData.counts.pending) || 0
    const openCount =
      ((state.ticketsData && state.ticketsData.counts && state.ticketsData.counts.open) || 0) +
      ((state.ticketsData && state.ticketsData.counts && state.ticketsData.counts.acknowledged) || 0)
    const summaryTs =
      (state.contractSummaryData && state.contractSummaryData.generatedAt) ||
      (data && data.contractSummary && data.contractSummary.summaryUpdatedAt) ||
      ''
    const chiefBridge = (data && data.chiefBridge) || null
    const bridgeConnected = Boolean(chiefBridge && chiefBridge.connected)
    return h(
      'div',
      { className: 'dshg-card' },
      h(
        'div',
        { className: 'dshg-sec-head' },
        h('span', null, t.opsContractTitle),
        h(
          'div',
          { className: 'dshg-actions' },
          h(
            'span',
            { className: 'dshg-badge', 'data-tone': pendingCount + openCount > 0 ? 'blue' : 'ok' },
            `${pendingCount} / ${openCount}`,
          ),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-btn dshg-btn-sm',
              disabled: Boolean(state.busyKey),
              onClick: () => syncSummaryProjection(activeProfile),
            },
            t.opsContractSyncBtn,
          ),
        ),
      ),
      h('div', { className: 'dshg-sec-sub' }, t.opsContractSub),
      h(
        'div',
        { className: 'dshg-row', style: { marginTop: 2, marginBottom: 2, gap: 6, flexWrap: 'wrap' } },
        h(
          'span',
          { className: 'dshg-badge', 'data-tone': bridgeConnected ? 'ok' : 'muted' },
          bridgeConnected ? t.opsChiefBridgeOnBadge : t.opsChiefBridgeOffBadge,
        ),
        h(
          'span',
          { className: 'dshg-mono', style: { fontSize: 11 } },
          bridgeConnected
            ? t.opsChiefBridgeConnectedLine(chiefBridge.lastPipeACollectAt ? formatTimeShort(chiefBridge.lastPipeACollectAt) : '')
            : t.opsChiefBridgeStandbyLine,
        ),
      ),
      h('div', { className: 'dshg-mono' }, t.opsContractSummaryLine(summaryTs ? formatTimeShort(summaryTs) : '')),
      state.cardFeedback && state.cardFeedback.contract
        ? h(
            'div',
            { className: 'dshg-inline-feedback', 'data-tone': state.cardFeedback.contract.tone },
            state.cardFeedback.contract.text,
          )
        : null,
      h(
        'div',
        { className: 'dshg-row', style: { marginTop: 4 } },
        h('strong', { style: { fontSize: 11.5 } }, t.opsContractPlansTitle),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            onClick: () => patch({ showCreatePlan: !state.showCreatePlan }),
          },
          state.showCreatePlan ? t.opsContractClosePlanBtn : t.opsContractNewPlanBtn,
        ),
      ),
      state.showCreatePlan
        ? h(
            'div',
            { className: 'dshg-drawer' },
            h(
              'div',
              { className: 'dshg-drawer-row' },
              h(
                'select',
                {
                  className: 'dshg-select',
                  value: state.planOpDraft,
                  onChange: (e) => patch({ planOpDraft: e.target.value }),
                },
                h('option', { value: 'scene-apply' }, translateContractOp('scene-apply', state.lang)),
                h('option', { value: 'repair-links' }, translateContractOp('repair-links', state.lang)),
              ),
              state.planOpDraft === 'scene-apply'
                ? h(
                    'select',
                    {
                      className: 'dshg-select',
                      value: state.planSceneDraft,
                      onChange: (e) => patch({ planSceneDraft: e.target.value }),
                    },
                    ...scenesList.map((sc) =>
                      h('option', { key: sc.id, value: sc.id }, translateSceneMeta(sc, state.lang).name),
                    ),
                    scenesList.length === 0 ? h('option', { value: 'lean-coding' }, 'lean-coding') : null,
                  )
                : null,
            ),
            h(
              'div',
              { className: 'dshg-drawer-row' },
              h('input', {
                type: 'text',
                className: 'dshg-input',
                value: state.planReasonDraft,
                placeholder: t.opsContractReasonPlaceholder,
                onChange: (e) => patch({ planReasonDraft: e.target.value }),
              }),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                  disabled: Boolean(state.busyKey),
                  onClick: () => createContractPlanAction(activeProfile),
                },
                t.opsContractPlanCreateBtn,
              ),
            ),
          )
        : null,
      plansList.length > 0
        ? h(
            'div',
            { className: 'dshg-list' },
            ...plansList.slice(0, 6).map((pl) =>
              h(
                'div',
                { key: pl.planId, className: 'dshg-item' },
                h(
                  'div',
                  { className: 'dshg-item-title' },
                  h(
                    'span',
                    {
                      className: 'dshg-badge',
                      'data-tone':
                        pl.status === 'executed' ? 'ok' : pl.status === 'pending' ? 'blue' : pl.status === 'failed' ? 'warn' : 'muted',
                    },
                    translateContractPlanStatus(pl.status, state.lang),
                  ),
                  h('span', { className: 'dshg-pill' }, `${pl.tier} · ${translateContractOp(pl.operation, state.lang)}`),
                  h('span', { className: 'dshg-mono' }, pl.planId),
                ),
                h('div', { className: 'dshg-sec-sub' }, pl.summary),
                pl.rollbackSnapshotId
                  ? h('div', { className: 'dshg-mono' }, t.opsContractRollbackTag(pl.rollbackSnapshotId))
                  : null,
                pl.status === 'pending'
                  ? h(
                      'div',
                      { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
                      h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                          disabled: Boolean(state.busyKey),
                          onClick: () => approveContractPlanAction(pl.planId),
                        },
                        t.opsContractPlanApproveBtn,
                      ),
                      h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-sm',
                          disabled: Boolean(state.busyKey),
                          onClick: () => cancelContractPlanAction(pl.planId),
                        },
                        t.opsContractPlanCancelBtn,
                      ),
                    )
                  : null,
              ),
            ),
          )
        : h('div', { className: 'dshg-sec-sub' }, t.opsContractPlansEmpty),
      h(
        'div',
        { className: 'dshg-row', style: { marginTop: 6 } },
        h('strong', { style: { fontSize: 11.5 } }, t.opsContractTicketsTitle),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            onClick: () => patch({ showCreateTicket: !state.showCreateTicket }),
          },
          state.showCreateTicket ? t.opsContractCloseTicketBtn : t.opsContractNewTicketBtn,
        ),
      ),
      state.showCreateTicket
        ? h(
            'div',
            { className: 'dshg-drawer' },
            h(
              'div',
              { className: 'dshg-drawer-row' },
              h(
                'select',
                {
                  className: 'dshg-select',
                  value: state.ticketCatDraft,
                  onChange: (e) => patch({ ticketCatDraft: e.target.value }),
                },
                ...['host-restart', 'process-unlock', 'cold-package-op', 'vault-dpapi', 'runtime-upgrade'].map((cat) =>
                  h('option', { key: cat, value: cat }, translateTicketCategory(cat, state.lang)),
                ),
              ),
              h(
                'select',
                {
                  className: 'dshg-select',
                  value: state.ticketPriDraft,
                  onChange: (e) => patch({ ticketPriDraft: e.target.value }),
                },
                ...['high', 'normal', 'low'].map((pri) =>
                  h('option', { key: pri, value: pri }, translateTicketPriority(pri, state.lang)),
                ),
              ),
            ),
            h('input', {
              type: 'text',
              className: 'dshg-input',
              value: state.ticketTitleDraft,
              placeholder: t.opsContractTicketTitlePlaceholder,
              onChange: (e) => patch({ ticketTitleDraft: e.target.value }),
            }),
            h(
              'div',
              { className: 'dshg-drawer-row' },
              h('input', {
                type: 'text',
                className: 'dshg-input',
                value: state.ticketDetailDraft,
                placeholder: t.opsContractTicketDetailPlaceholder,
                onChange: (e) => patch({ ticketDetailDraft: e.target.value }),
              }),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                  disabled: Boolean(state.busyKey || !state.ticketTitleDraft.trim()),
                  onClick: () => createContractTicketAction(activeProfile),
                },
                t.opsContractTicketCreateBtn,
              ),
            ),
          )
        : null,
      ticketSuggs.length > 0
        ? h(
            'div',
            { className: 'dshg-drawer' },
            h('strong', { style: { fontSize: 11 } }, t.opsContractSuggestHeader),
            ...ticketSuggs.slice(0, 3).map((sg, idx) =>
              h(
                'div',
                { key: idx, className: 'dshg-row' },
                h(
                  'div',
                  { className: 'dshg-item-main' },
                  h('div', { style: { fontSize: 11 } }, `[${translateTicketCategory(sg.category, state.lang)}] ${sg.title}`),
                ),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    disabled: Boolean(state.busyKey),
                    onClick: () => createContractTicketAction(activeProfile, sg),
                  },
                  t.opsContractOneClickTicketBtn,
                ),
              ),
            ),
          )
        : null,
      ticketsList.length > 0
        ? h(
            'div',
            { className: 'dshg-list' },
            ...ticketsList.slice(0, 8).map((tk) =>
              h(
                'div',
                { key: tk.ticketId, className: 'dshg-item' },
                h(
                  'div',
                  { className: 'dshg-item-title' },
                  h(
                    'span',
                    {
                      className: 'dshg-badge',
                      'data-tone': tk.status === 'resolved' ? 'ok' : tk.status === 'open' ? 'warn' : 'muted',
                    },
                    translateTicketStatus(tk.status, state.lang),
                  ),
                  h('span', { className: 'dshg-pill' }, translateTicketCategory(tk.category, state.lang)),
                  h('span', { className: 'dshg-pill' }, translateTicketPriority(tk.priority, state.lang)),
                  h('span', { style: { fontSize: 11.5 } }, tk.title),
                ),
                tk.suggestedAction ? h('div', { className: 'dshg-sec-sub' }, tk.suggestedAction) : null,
                tk.status === 'open' || tk.status === 'acknowledged'
                  ? h(
                      'div',
                      { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
                      tk.status === 'open'
                        ? h(
                            'button',
                            {
                              type: 'button',
                              className: 'dshg-btn dshg-btn-sm',
                              disabled: Boolean(state.busyKey),
                              onClick: () => updateContractTicketAction(tk.ticketId, 'acknowledged'),
                            },
                            t.opsContractTicketAckBtn,
                          )
                        : null,
                      h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                          disabled: Boolean(state.busyKey),
                          onClick: () => updateContractTicketAction(tk.ticketId, 'resolved'),
                        },
                        t.opsContractTicketResolveBtn,
                      ),
                      h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-sm',
                          disabled: Boolean(state.busyKey),
                          onClick: () => updateContractTicketAction(tk.ticketId, 'dismissed'),
                        },
                        t.opsContractTicketDismissBtn,
                      ),
                      isWin && guard.installed
                        ? h(
                            'button',
                            {
                              type: 'button',
                              className: 'dshg-btn dshg-btn-sm',
                              disabled: Boolean(state.busyKey),
                              onClick: () => postAction('/open', {}, 'open-desktop', (r) => r.message || t.openDesktopBtn),
                            },
                            t.opsContractHandoverBtn,
                          )
                        : null,
                    )
                  : null,
              ),
            ),
          )
        : h('div', { className: 'dshg-sec-sub' }, t.opsContractTicketsEmpty),
    )
  })()
}
