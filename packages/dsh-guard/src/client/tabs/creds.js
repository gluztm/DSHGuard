import { BoundaryDisclosure, ToggleSwitch } from '../components/common.js'
import { LockIcon } from '../components/icons.js'
import { ENV_KEY_PRESETS } from '../constants.js'
import { translateCacheOpt, translateReasoningOpt, translateRoutingCheck, translateSeverity } from '../i18n/index.js'
import { h } from '../react-runtime.js'
import { postAction } from '../runtime/api-core.js'
import { fetchRouting, saveProviderTuning, toggleModelState } from '../runtime/api-ops.js'
import { patch } from '../runtime/store.js'

export function renderCredsTab(ctx) {
  const {
    state,
    t,
    data,
    isWin,
    installerUrl,
    releaseUrl,
    activeProfile,
    credentials,
    providers,
  } = ctx
  const routingData = state.routingData
  const routingMap = new Map()
  if (routingData && Array.isArray(routingData.providers)) {
    for (const rp of routingData.providers) routingMap.set(rp.id, rp)
  }
  const orphanKeySet = new Set(
    routingData && Array.isArray(routingData.orphanCredentialKeys)
      ? routingData.orphanCredentialKeys.map((k) => k.key)
      : [],
  )
  const displayProviders =
    routingData && Array.isArray(routingData.providers) && routingData.providers.length > 0
      ? routingData.providers
      : providers

  return h(
    'div',
    { className: 'dshg-tab-body' },
    h(
      'div',
      { className: 'dshg-card' },
      h(
        'div',
        { className: 'dshg-sec-head' },
        h('span', null, t.providersTitle),
        h(
          'div',
          { className: 'dshg-actions' },
          h('span', { className: 'dshg-badge', 'data-tone': 'blue' }, String(displayProviders.length)),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-btn dshg-btn-sm',
              disabled: Boolean(state.busyKey),
              onClick: () => fetchRouting(activeProfile),
            },
            t.refresh,
          ),
        ),
      ),
      displayProviders.length > 0
        ? h(
            'div',
            { className: 'dshg-list' },
            ...displayProviders.map((prov) => {
              const rp = routingMap.get(prov.id) || prov
              const editingThis = Boolean(prov.apiKeyEnv && state.editProviderKey === prov.id)
              const tuningThis = state.tuneProviderId === prov.id
              const modelsOpen = state.modelsProviderId === prov.id
              const statusTone = rp.status === 'error' ? 'warn' : rp.status === 'warn' ? 'warn' : 'ok'
              const statusText =
                rp.status === 'error'
                  ? t.routingHealthError
                  : rp.status === 'warn'
                    ? t.routingHealthWarn
                    : t.routingHealthOk
              const provModels = Array.isArray(rp.models) ? rp.models : []
              const activeModelCount =
                rp.activeModelCount !== undefined ? rp.activeModelCount : provModels.length

              return h(
                'div',
                { key: prov.id, className: 'dshg-item' },
                h(
                  'div',
                  { className: 'dshg-item-row' },
                  h(
                    'div',
                    { className: 'dshg-item-main' },
                    h(
                      'div',
                      { className: 'dshg-item-title' },
                      h('span', null, prov.displayName || prov.id),
                      rp.status
                        ? h('span', { className: 'dshg-badge', 'data-tone': statusTone }, statusText)
                        : null,
                      h('span', { className: 'dshg-pill' }, rp.effectiveApi || prov.api || 'catalog'),
                      h('span', { className: 'dshg-pill' }, `${activeModelCount}/${provModels.length} ${t.modelsUnit}`),
                    ),
                    prov.baseURL ? h('div', { className: 'dshg-mono' }, prov.baseURL) : null,
                    h(
                      'div',
                      { className: 'dshg-pills', style: { marginTop: 2 } },
                      prov.apiKeyEnv
                        ? h(
                            'span',
                            { className: 'dshg-badge', 'data-tone': prov.keyConfigured ? 'ok' : 'warn' },
                            `${prov.apiKeyEnv} · ${prov.keyConfigured ? t.keyReady : t.keyMissing}`,
                          )
                        : null,
                      rp.reasoning ? h('span', { className: 'dshg-pill' }, `reasoning=${rp.reasoning}`) : null,
                      rp.cacheRetention ? h('span', { className: 'dshg-pill' }, `cache=${rp.cacheRetention}`) : null,
                    ),
                  ),
                ),
                Array.isArray(rp.checks) && rp.checks.filter((c) => c.severity === 'error' || c.severity === 'warn').length > 0
                  ? h(
                      'div',
                      { className: 'dshg-drawer', style: { gap: 3 } },
                      ...rp.checks
                        .filter((c) => c.severity === 'error' || c.severity === 'warn')
                        .map((c, idx) =>
                          h(
                            'div',
                            { key: idx, style: { fontSize: 11, color: '#d97706' } },
                            `[${translateSeverity(c.severity, t)}] ${translateRoutingCheck(c, rp, state.lang)}`,
                          ),
                        ),
                    )
                  : null,
                h(
                  'div',
                  { className: 'dshg-actions', style: { flexWrap: 'wrap', marginTop: 2 } },
                  prov.apiKeyEnv
                    ? h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-sm',
                          onClick: () =>
                            patch({
                              editProviderKey: editingThis ? '' : prov.id,
                              draftSecret: '',
                            }),
                        },
                        editingThis ? t.closeBtn : prov.keyConfigured ? t.updateKeyBtn : t.setKeyBtn,
                      )
                    : null,
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      onClick: () =>
                        patch({
                          tuneProviderId: tuningThis ? '' : prov.id,
                          draftReasoning: rp.reasoning || '',
                          draftCacheRetention: rp.cacheRetention || '',
                        }),
                    },
                    tuningThis ? t.routingCloseTuneBtn : t.routingTuneBtn,
                  ),
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      onClick: () => patch({ modelsProviderId: modelsOpen ? '' : prov.id }),
                    },
                    modelsOpen ? t.routingHideModelsBtn : `${t.routingModelsBtn} (${provModels.length})`,
                  ),
                ),
                state.cardFeedback && state.cardFeedback[`prov:${prov.id}`]
                  ? h(
                      'div',
                      {
                        className: 'dshg-inline-feedback',
                        'data-tone': state.cardFeedback[`prov:${prov.id}`].tone,
                      },
                      state.cardFeedback[`prov:${prov.id}`].text,
                    )
                  : null,
                editingThis
                  ? h(
                      'div',
                      { className: 'dshg-drawer' },
                      h(
                        'div',
                        { className: 'dshg-drawer-row' },
                        h('input', {
                          type: 'password',
                          className: 'dshg-input',
                          autoComplete: 'new-password',
                          value: state.draftSecret,
                          placeholder: t.keyPlaceholder,
                          onChange: (e) => patch({ draftSecret: e.target.value }),
                        }),
                        h(
                          'button',
                          {
                            type: 'button',
                            className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                            disabled: Boolean(state.busyKey || !state.draftSecret.trim()),
                            onClick: async () => {
                              const secret = state.draftSecret
                              patch({ draftSecret: '' })
                              const res = await postAction(
                                '/credential-key',
                                { key: prov.apiKeyEnv, value: secret },
                                `write-${prov.apiKeyEnv}`,
                                (r, copy) => copy.keyWrittenToast(r.key),
                                `prov:${prov.id}`,
                              )
                              if (res && res.ok) {
                                patch({ editProviderKey: '' })
                                fetchRouting(activeProfile)
                              }
                            },
                          },
                          state.busyKey === `write-${prov.apiKeyEnv}` ? t.writingKeyBtn : t.writeKeyBtn,
                        ),
                      ),
                    )
                  : null,
                tuningThis
                  ? h(
                      'div',
                      { className: 'dshg-drawer' },
                      h(
                        'div',
                        { className: 'dshg-row' },
                        h('span', { className: 'dshg-sec-sub' }, t.routingReasoningLabel),
                        h(
                          'select',
                          {
                            className: 'dshg-select',
                            value: state.draftReasoning,
                            onChange: (e) => patch({ draftReasoning: e.target.value }),
                          },
                          h('option', { value: '' }, t.routingDefaultOption),
                          ...['off', 'minimal', 'low', 'medium', 'high', 'xhigh', 'max'].map((lv) =>
                            h('option', { key: lv, value: lv }, translateReasoningOpt(lv, state.lang)),
                          ),
                        ),
                      ),
                      h(
                        'div',
                        { className: 'dshg-row' },
                        h('span', { className: 'dshg-sec-sub' }, t.routingCacheLabel),
                        h(
                          'select',
                          {
                            className: 'dshg-select',
                            value: state.draftCacheRetention,
                            onChange: (e) => patch({ draftCacheRetention: e.target.value }),
                          },
                          h('option', { value: '' }, t.routingDefaultOption),
                          ...['none', 'short', 'long'].map((cv) =>
                            h('option', { key: cv, value: cv }, translateCacheOpt(cv, state.lang)),
                          ),
                        ),
                      ),
                      h(
                        'div',
                        { className: 'dshg-actions', style: { justifyContent: 'flex-end' } },
                        h(
                          'button',
                          {
                            type: 'button',
                            className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                            disabled: Boolean(state.busyKey),
                            onClick: () => saveProviderTuning(activeProfile, prov.id),
                          },
                          t.routingSaveTuneBtn,
                        ),
                      ),
                    )
                  : null,
                modelsOpen
                  ? h(
                      'div',
                      { className: 'dshg-drawer' },
                      provModels.length > 0
                        ? provModels.map((m) =>
                            h(
                              'div',
                              { key: m.id, className: 'dshg-row' },
                              h(
                                'div',
                                { style: { display: 'flex', flexDirection: 'column', gap: 1, minWidth: 0 } },
                                h('span', { className: 'dshg-mono' }, m.id),
                                m.name && m.name !== m.id ? h('span', { className: 'dshg-sec-sub' }, m.name) : null,
                              ),
                              h(ToggleSwitch, {
                                on: !m.disabled,
                                busy: state.busyKey === `model-${prov.id}-${m.id}`,
                                title: `${prov.id}/${m.id}`,
                                onToggle: () =>
                                  toggleModelState(activeProfile, prov.id, m.id, !m.disabled),
                              }),
                            ),
                          )
                        : h('div', { className: 'dshg-sec-sub' }, t.routingModelsEmpty),
                    )
                  : null,
              )
            }),
          )
        : h('div', { className: 'dshg-sec-sub' }, t.providersEmpty),
    ),

    h(
      'div',
      { className: 'dshg-card' },
      h(
        'div',
        { className: 'dshg-sec-head' },
        h('span', null, t.credsAuditTitle),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            onClick: () => patch({ showAddKey: !state.showAddKey, newKeySecret: '' }),
          },
          state.showAddKey ? t.closeBtn : t.addKeyToggle,
        ),
      ),
      h('div', { className: 'dshg-sec-sub' }, t.credsAuditSub),
      orphanKeySet.size > 0
        ? h('div', { className: 'dshg-inline-feedback', 'data-tone': 'warn' }, t.routingOrphanHint(orphanKeySet.size))
        : null,
      state.showAddKey
        ? h(
            'div',
            { className: 'dshg-drawer', style: { borderTop: 'none', paddingTop: 0 } },
            h(
              'select',
              {
                className: 'dshg-select',
                value: '',
                onChange: (e) => {
                  const val = e.target.value
                  if (val) patch({ newKeyName: val })
                },
              },
              h('option', { value: '' }, t.presetSelectPlaceholder),
              ...ENV_KEY_PRESETS.map((pr) =>
                h('option', { key: pr.id, value: pr.envKey }, `${pr.label} (${pr.envKey})`),
              ),
            ),
            h('input', {
              type: 'text',
              className: 'dshg-input',
              value: state.newKeyName,
              placeholder: t.envNameLabel,
              onChange: (e) => patch({ newKeyName: e.target.value }),
            }),
            h(
              'div',
              { className: 'dshg-drawer-row' },
              h('input', {
                type: 'password',
                className: 'dshg-input',
                autoComplete: 'new-password',
                value: state.newKeySecret,
                placeholder: t.keyPlaceholder,
                onChange: (e) => patch({ newKeySecret: e.target.value }),
              }),
              h(
                'button',
                {
                  type: 'button',
                  className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                  disabled: Boolean(state.busyKey || !state.newKeyName.trim() || !state.newKeySecret.trim()),
                  onClick: async () => {
                    const keyName = state.newKeyName.trim()
                    const secret = state.newKeySecret
                    patch({ newKeySecret: '' })
                    const res = await postAction(
                      '/credential-key',
                      { key: keyName, value: secret },
                      'write-custom-key',
                      (r, copy) => copy.keyWrittenToast(r.key),
                    )
                    if (res && res.ok) {
                      patch({ newKeyName: '', showAddKey: false })
                      fetchRouting(activeProfile)
                    }
                  },
                },
                state.busyKey === 'write-custom-key' ? t.writingKeyBtn : t.writeKeyBtn,
              ),
            ),
          )
        : null,
      credentials.keys && credentials.keys.length > 0
        ? h(
            'div',
            { className: 'dshg-list' },
            ...credentials.keys.map((k) =>
              h(
                'div',
                { key: k.key, className: 'dshg-item', style: { padding: '6px 9px' } },
                h(
                  'div',
                  { className: 'dshg-item-row' },
                  h(
                    'span',
                    {
                      className: 'dshg-mono',
                      style: {
                        color: 'var(--dshg-text)',
                        fontWeight: 500,
                        display: 'inline-flex',
                        alignItems: 'center',
                        gap: 5,
                      },
                    },
                    k.protected ? h(LockIcon, { size: 12 }) : null,
                    k.key,
                  ),
                  h(
                    'div',
                    { className: 'dshg-actions' },
                    orphanKeySet.has(k.key)
                      ? h('span', { className: 'dshg-badge', 'data-tone': 'warn' }, t.routingOrphanTag)
                      : null,
                    k.protected
                      ? h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, t.credProtected)
                      : h(
                          'span',
                          { className: 'dshg-badge', 'data-tone': k.present ? 'ok' : 'blue' },
                          k.present ? t.credPresent : t.credEnvOnly,
                        ),
                  ),
                ),
              ),
            ),
          )
        : h('div', { className: 'dshg-sec-sub' }, t.credsEmpty),
    ),

    h(BoundaryDisclosure, {
      summary: t.boundaryCredsSummary,
      p1: t.boundaryCredsP1,
      p2: t.boundaryCredsP2,
      isWin,
      installerUrl,
      releaseUrl,
      t,
    }),
  )
}
