import { ChevronIcon } from '../components/icons.js'
import { translateBaselineCheck, translateCategory, translatePosture, translateSectionName, translateSeverity } from '../i18n/index.js'
import { h } from '../react-runtime.js'
import { applyBlueprintAction, exportBlueprintAction, fetchBaseline, previewBlueprintAction } from '../runtime/api-ops.js'
import { patch } from '../runtime/store.js'

export function renderOpsGovernanceCards(ctx) {
  const { state, t, activeProfile, profileLabel } = ctx
  const card4 =   (() => {
    const base = state.baselineData || {
      posture: 'balanced',
      counts: { high: 0, warn: 0, info: 0, pass: 0 },
      checks: [],
    }
    const alertChecks = (base.checks || []).filter((c) => c.severity === 'high' || c.severity === 'warn')
    const infoPassChecks = (base.checks || []).filter((c) => c.severity === 'pass' || c.severity === 'info')
    const postureTone =
      base.posture === 'review-needed'
        ? 'warn'
        : base.posture === 'permissive'
          ? 'blue'
          : 'ok'
    return h(
      'div',
      { className: 'dshg-card' },
      h(
        'div',
        { className: 'dshg-sec-head' },
        h('span', null, t.opsBaselineTitle),
        h(
          'div',
          { className: 'dshg-actions' },
          h('span', { className: 'dshg-badge', 'data-tone': postureTone }, translatePosture(base.posture, t)),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-btn dshg-btn-sm',
              disabled: Boolean(state.busyKey),
              onClick: () => fetchBaseline(activeProfile),
            },
            t.opsBaselineRescanBtn,
          ),
        ),
      ),
      h('div', { className: 'dshg-sec-sub' }, t.opsBaselineSub),
      h(
        'div',
        { className: 'dshg-pills' },
        h('span', { className: 'dshg-badge', 'data-tone': (base.counts?.high || 0) > 0 ? 'warn' : 'ok' }, `${t.sevHigh} ${base.counts?.high || 0}`),
        h('span', { className: 'dshg-badge', 'data-tone': (base.counts?.warn || 0) > 0 ? 'warn' : 'ok' }, `${t.sevWarn} ${base.counts?.warn || 0}`),
        h('span', { className: 'dshg-badge', 'data-tone': 'blue' }, `${t.sevInfo} ${base.counts?.info || 0}`),
        h('span', { className: 'dshg-badge', 'data-tone': 'ok' }, `${t.sevPass} ${base.counts?.pass || 0}`),
      ),
      alertChecks.length > 0
        ? h(
            'div',
            { className: 'dshg-list' },
            ...alertChecks.map((ch, idx) => {
              const bc = translateBaselineCheck(ch, state.lang)
              return h(
                'div',
                { key: `${ch.code}-${idx}`, className: 'dshg-item' },
                h(
                  'div',
                  { className: 'dshg-item-title' },
                  h('span', { className: 'dshg-badge', 'data-tone': 'warn' }, translateSeverity(ch.severity, t)),
                  h('span', { className: 'dshg-pill' }, translateCategory(ch.category, t)),
                  h('span', { style: { fontSize: 11.5 } }, bc.message),
                ),
                bc.suggestion ? h('div', { className: 'dshg-sec-sub' }, bc.suggestion) : null,
              )
            }),
          )
        : null,
      infoPassChecks.length > 0
        ? h(
            'details',
            { className: 'dshg-boundary' },
            h('summary', null, h('span', null, t.opsBaselinePassToggle(infoPassChecks.length)), h(ChevronIcon, { size: 13 })),
            h(
              'div',
              { className: 'dshg-boundary-body' },
              ...infoPassChecks.map((ch, idx) => {
                const bc = translateBaselineCheck(ch, state.lang)
                return h(
                  'div',
                  { key: `pass-${ch.code}-${idx}`, className: 'dshg-row' },
                  h('span', { className: 'dshg-pill' }, translateCategory(ch.category, t)),
                  h('span', { style: { fontSize: 11, flex: 1 } }, bc.message),
                )
              }),
            ),
          )
        : null,
    )
  })()
  const card5 =   h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, t.opsBlueprintTitle),
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-btn dshg-btn-sm',
          onClick: () => patch({ showBlueprintImport: !state.showBlueprintImport }),
        },
        state.showBlueprintImport ? t.opsBlueprintCloseImport : t.opsBlueprintImportToggle,
      ),
    ),
    h('div', { className: 'dshg-sec-sub' }, t.opsBlueprintSub),
    h(
      'div',
      { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
          disabled: Boolean(state.busyKey),
          onClick: () => exportBlueprintAction(activeProfile, 'download'),
        },
        t.opsBlueprintExportBtn,
      ),
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-btn dshg-btn-sm',
          disabled: Boolean(state.busyKey),
          onClick: () => exportBlueprintAction(activeProfile, 'copy'),
        },
        t.opsBlueprintCopyBtn,
      ),
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-btn dshg-btn-sm',
          disabled: Boolean(state.busyKey),
          onClick: () => exportBlueprintAction(activeProfile, 'save'),
        },
        t.opsBlueprintSaveBtn,
      ),
    ),
    state.cardFeedback && state.cardFeedback.blueprint
      ? h(
          'div',
          {
            className: 'dshg-inline-feedback',
            'data-tone': state.cardFeedback.blueprint.tone,
          },
          state.cardFeedback.blueprint.text,
        )
      : null,
    state.showBlueprintImport
      ? h(
          'div',
          { className: 'dshg-drawer' },
          h('textarea', {
            className: 'dshg-textarea',
            value: state.blueprintDraftJson,
            placeholder: t.opsBlueprintPastePlaceholder,
            onChange: (e) => patch({ blueprintDraftJson: e.target.value, blueprintPlan: null }),
          }),
          h(
            'div',
            { className: 'dshg-toolbar' },
            h(
              'div',
              { className: 'dshg-chk-grid' },
              ...['providers', 'mcp-servers', 'permissions', 'skills'].map((sec) =>
                h(
                  'label',
                  { key: sec, className: 'dshg-chk-label' },
                  h('input', {
                    type: 'checkbox',
                    checked: Boolean(state.blueprintSections[sec]),
                    onChange: (e) =>
                      patch({
                        blueprintSections: { ...state.blueprintSections, [sec]: Boolean(e.target.checked) },
                        blueprintPlan: null,
                      }),
                  }),
                  h('span', null, translateSectionName(sec, t)),
                ),
              ),
            ),
            h(
              'label',
              { className: 'dshg-chk-label' },
              h('input', {
                type: 'checkbox',
                checked: Boolean(state.blueprintOverwrite),
                onChange: (e) => patch({ blueprintOverwrite: Boolean(e.target.checked), blueprintPlan: null }),
              }),
              h('span', null, t.opsBlueprintOverwrite),
            ),
          ),
          h(
            'div',
            { className: 'dshg-actions', style: { flexWrap: 'wrap', justifyContent: 'space-between' } },
            h(
              'label',
              { className: 'dshg-btn dshg-btn-sm', style: { cursor: 'pointer' } },
              t.opsBlueprintFileBtn,
              h('input', {
                type: 'file',
                accept: '.json,application/json',
                style: { display: 'none' },
                onChange: (e) => {
                  const file = e.target.files && e.target.files[0]
                  if (!file) return
                  const reader = new FileReader()
                  reader.onload = () => {
                    patch({ blueprintDraftJson: String(reader.result || ''), blueprintPlan: null })
                  }
                  reader.readAsText(file)
                },
              }),
            ),
            h(
              'div',
              { className: 'dshg-actions' },
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm',
                  disabled: Boolean(state.busyKey || !state.blueprintDraftJson.trim()),
                  onClick: () => previewBlueprintAction(activeProfile),
                },
                t.opsBlueprintPreviewBtn,
              ),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                  disabled: Boolean(
                    state.busyKey ||
                      !state.blueprintPlan ||
                      !state.blueprintPlan.ok ||
                      state.blueprintPlan.totalChanges === 0,
                  ),
                  onClick: () => applyBlueprintAction(activeProfile),
                },
                t.opsBlueprintApplyBtn,
              ),
            ),
          ),
          state.blueprintPlan && state.blueprintPlan.ok
            ? h(
                'div',
                { className: 'dshg-preview-box' },
                h(
                  'strong',
                  { style: { fontSize: 11.5 } },
                  t.bpPreHeader(profileLabel(state.blueprintPlan.target), state.blueprintPlan.totalChanges),
                ),
                h(
                  'div',
                  { className: 'dshg-sec-sub' },
                  t.bpPreDetail(
                    state.blueprintPlan.providers.add.length,
                    state.blueprintPlan.providers.update.length,
                    state.blueprintPlan.mcpServers.add.length,
                    state.blueprintPlan.mcpServers.update.length,
                    state.blueprintPlan.permissions.willChange,
                    state.blueprintPlan.skills.update.length,
                  ),
                ),
                state.blueprintPlan.missingDependencies.length > 0
                  ? h(
                      'div',
                      { className: 'dshg-mono' },
                      t.bpPreMissingDeps(state.blueprintPlan.missingDependencies.map((d) => d.name).join(', ')),
                    )
                  : null,
                state.blueprintPlan.missingCredentials.length > 0
                  ? h(
                      'div',
                      { className: 'dshg-mono' },
                      t.bpPreMissingCreds(state.blueprintPlan.missingCredentials.join(', ')),
                    )
                  : null,
              )
            : null,
        )
      : null,
  )
  return [card4, card5]
}
