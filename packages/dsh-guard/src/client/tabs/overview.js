import { CheckCircleIcon } from '../components/icons.js'
import { translateIssueText, translatePosture } from '../i18n/index.js'
import { h } from '../react-runtime.js'
import { postAction } from '../runtime/api-core.js'
import { patch } from '../runtime/store.js'

export function renderOverviewTab(ctx) {
  const {
    state,
    t,
    data,
    snapshots,
    activeProfile,
    profileLabel,
    currentProf,
    issues,
    brokenLinks,
    totalBrokenLinks,
    activeCtxProfile,
    levelLabel,
    levelTone,
  } = ctx
  return h(
  'div',
  { className: 'dshg-tab-body' },
  totalBrokenLinks > 0
    ? h(
        'div',
        { className: 'dshg-card', style: { borderColor: 'var(--dshg-warn-border)' } },
        h(
          'div',
          { className: 'dshg-sec-head' },
          h('span', null, `${t.brokenLabel} (${totalBrokenLinks})`),
          h(
            'div',
            { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
            h(
              'button',
              {
                type: 'button',
                className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                disabled: Boolean(state.busyKey),
                onClick: () =>
                  postAction(
                    '/repair-links',
                    { target: activeProfile },
                    `repair-${activeProfile}`,
                    (res) => (res && res.message) || `${profileLabel(activeProfile)} 断链处理完成：修复 ${res.repairedCount}，未解析 ${res.unresolvableCount}`,
                  ),
              },
              state.busyKey === `repair-${activeProfile}` ? t.repairingBtn : `${t.repairLinksBtn} (${profileLabel(activeProfile)})`,
            ),
          ),
        ),
        h(
          'div',
          { className: 'dshg-pills' },
          ...brokenLinks.map((b, i) => h('span', { key: `${b.name}-${i}`, className: 'dshg-pill' }, b.name)),
        ),
      )
    : null,

  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, `${t.secProfiles} · ${profileLabel(activeProfile)}`),
      h(
        'span',
        { className: 'dshg-badge', 'data-tone': currentProf.exists ? 'ok' : 'muted' },
        currentProf.exists ? t.present : t.absent,
      ),
    ),
    h('div', { className: 'dshg-row' }, h('span', { style: { color: 'var(--dshg-text-3)' } }, t.depsLabel), h('span', { className: 'dshg-mono' }, String(currentProf.totalDependencies || 0))),
    h('div', { className: 'dshg-row' }, h('span', { style: { color: 'var(--dshg-text-3)' } }, t.thirdPartyLabel), h('span', { className: 'dshg-mono' }, String(currentProf.thirdPartyCount || 0))),
    h('div', { className: 'dshg-row' }, h('span', { style: { color: 'var(--dshg-text-3)' } }, t.mcpLabel), h('span', { className: 'dshg-mono' }, String(currentProf.mcpCount || 0))),
    h('div', { className: 'dshg-row' }, h('span', { style: { color: 'var(--dshg-text-3)' } }, t.disabledLabel), h('span', { className: 'dshg-mono' }, String(currentProf.disabledEntryCount || 0))),
  ),

  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, `${t.contextCardTitle} (${profileLabel(activeCtxProfile.profile)})`),
      h(
        'span',
        { className: 'dshg-badge', 'data-tone': levelTone(activeCtxProfile.level) },
        `${levelLabel(activeCtxProfile.level)} · ${t.contextTokens(activeCtxProfile.estimatedBaseTokens || 0)}`,
      ),
    ),
    h(
      'div',
      { className: 'dshg-sec-sub' },
      t.contextStatsLine(
        activeCtxProfile.enabledPlugins || 0,
        activeCtxProfile.enabledMcps || 0,
        activeCtxProfile.modelVisibleSkills || 0,
      ),
    ),
    h(
      'div',
      { className: 'dshg-actions' },
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-btn dshg-btn-sm',
          onClick: () => patch({ tab: 'context' }),
        },
        t.quickGoContext,
      ),
    ),
  ),

  data && (data.routingSummary || data.baselineSummary)
    ? h(
        'div',
        { className: 'dshg-card' },
        h(
          'div',
          { className: 'dshg-sec-head' },
          h('span', null, t.overviewPhase3Title),
          data.baselineSummary
            ? h(
                'span',
                {
                  className: 'dshg-badge',
                  'data-tone':
                    data.baselineSummary.highCount > 0
                      ? 'warn'
                      : data.baselineSummary.warnCount > 0
                        ? 'blue'
                        : 'ok',
                },
                translatePosture(data.baselineSummary.posture, t),
              )
            : null,
        ),
        data.routingSummary
          ? h(
              'div',
              { className: 'dshg-sec-sub' },
              t.overviewRoutingLine(
                data.routingSummary.providerCount || 0,
                data.routingSummary.activeModels || 0,
                data.routingSummary.totalModels || 0,
                data.routingSummary.orphanCredentialCount || 0,
              ),
            )
          : null,
        data.baselineSummary
          ? h(
              'div',
              { className: 'dshg-sec-sub' },
              t.overviewBaselineLine(
                translatePosture(data.baselineSummary.posture, t),
                data.baselineSummary.highCount || 0,
                data.baselineSummary.warnCount || 0,
              ),
            )
          : null,
        data.contractSummary
          ? h(
              'div',
              { className: 'dshg-sec-sub' },
              t.overviewContractLine(
                data.contractSummary.pendingPlans || 0,
                data.contractSummary.openTickets || 0,
              ),
            )
          : null,
        h(
          'div',
          { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-btn dshg-btn-sm',
              onClick: () => patch({ tab: 'creds' }),
            },
            t.quickGoModels,
          ),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-btn dshg-btn-sm',
              onClick: () => patch({ tab: 'ops' }),
            },
            t.quickGoOps,
          ),
        ),
      )
    : null,

  issues.length > 0
    ? h(
        'div',
        { className: 'dshg-card' },
        h('div', { className: 'dshg-sec-head' }, h('span', null, t.warningsTitle)),
        h(
          'div',
          { className: 'dshg-list' },
          ...issues.map((msg, idx) =>
            h('div', { key: idx, className: 'dshg-item', style: { fontSize: 11.5 } }, translateIssueText(msg, state.lang)),
          ),
        ),
      )
    : h(
        'div',
        { className: 'dshg-card' },
        h(
          'div',
          { className: 'dshg-item-row' },
          h(
            'div',
            { className: 'dshg-item-main' },
            h(
              'div',
              { className: 'dshg-item-title' },
              h(CheckCircleIcon, { size: 14, className: undefined }),
              h('span', null, t.allHealthyTitle),
            ),
            h('div', { className: 'dshg-sec-sub' }, t.allHealthySub),
          ),
        ),
        h(
          'div',
          { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
              disabled: Boolean(state.busyKey),
              onClick: () =>
                postAction(
                  '/snapshots/create',
                  { target: activeProfile, reason: t.snapQuickReason(activeProfile) },
                  'quick-snap',
                  (res, copy) => copy.snapCreatedToast(res.snapshot.id),
                ),
            },
            state.busyKey === 'quick-snap' ? t.snapCreating : t.quickSnapWeb,
          ),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-btn dshg-btn-sm',
              onClick: () => patch({ tab: 'plugins' }),
            },
            t.quickGoPlugins,
          ),
        ),
      ),
)
}
