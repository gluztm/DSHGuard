import { BoundaryDisclosure, ToggleSwitch } from '../components/common.js'
import { SearchIcon } from '../components/icons.js'
import { translateSceneMeta } from '../i18n/index.js'
import { h } from '../react-runtime.js'
import { postAction, probeMcpsForProfile } from '../runtime/api-core.js'
import { applySceneAction, deleteSceneAction, previewScene, saveSceneAction } from '../runtime/api-ops.js'
import { patch } from '../runtime/store.js'

export function renderPluginsTab(ctx) {
  const {
    state,
    t,
    data,
    isWin,
    installerUrl,
    releaseUrl,
    healthy,
    activeExtProfile,
    extTrack,
    filteredMcps,
    filteredPlugins,
    scenesList,
  } = ctx
  return h(
  'div',
  { className: 'dshg-tab-body' },
  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, t.scenesTitle),
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-btn dshg-btn-sm',
          onClick: () => patch({ showSaveScene: !state.showSaveScene }),
        },
        state.showSaveScene ? t.closeBtn : t.scenesSaveCurrent,
      ),
    ),
    h('div', { className: 'dshg-sec-sub' }, t.scenesSub),
    state.showSaveScene
      ? h(
          'div',
          { className: 'dshg-drawer' },
          h(
            'div',
            { className: 'dshg-drawer-row' },
            h('input', {
              type: 'text',
              className: 'dshg-input',
              value: state.draftSceneId,
              placeholder: t.scenesIdPlaceholder,
              onChange: (e) => patch({ draftSceneId: e.target.value }),
            }),
            h('input', {
              type: 'text',
              className: 'dshg-input',
              value: state.draftSceneName,
              placeholder: t.scenesNamePlaceholder,
              onChange: (e) => patch({ draftSceneName: e.target.value }),
            }),
            h(
              'button',
              {
                type: 'button',
                className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                disabled: Boolean(state.busyKey || !state.draftSceneId.trim()),
                onClick: () => saveSceneAction(activeExtProfile),
              },
              t.scenesSaveBtn,
            ),
          ),
        )
      : null,
    scenesList.length > 0
      ? h(
          'div',
          { className: 'dshg-list' },
          ...scenesList.map((sc) => {
            const scMeta = translateSceneMeta(sc, state.lang)
            return h(
              'div',
              { key: sc.id, className: 'dshg-item' },
              h(
                'div',
                { className: 'dshg-scene-row' },
                h(
                  'div',
                  { className: 'dshg-item-main' },
                  h(
                    'div',
                    { className: 'dshg-item-title' },
                    h('span', null, scMeta.name),
                    h('span', { className: 'dshg-pill' }, sc.builtin ? t.scenesBuiltinTag : t.scenesCustomTag),
                    h(
                      'span',
                      { className: 'dshg-badge', 'data-tone': sc.alreadyAligned ? 'ok' : 'blue' },
                      sc.alreadyAligned ? t.scenesAligned : t.scenesChangesCount(sc.totalChanges),
                    ),
                  ),
                  scMeta.description ? h('div', { className: 'dshg-sec-sub' }, scMeta.description) : null,
                ),
                h(
                  'div',
                  { className: 'dshg-actions' },
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      disabled: Boolean(state.busyKey),
                      onClick: () => previewScene(sc.id, activeExtProfile),
                    },
                    t.scenesPreviewBtn,
                  ),
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                      disabled: Boolean(state.busyKey || sc.alreadyAligned),
                      onClick: () => applySceneAction(sc.id, activeExtProfile),
                    },
                    t.scenesApplyBtn,
                  ),
                  !sc.builtin
                    ? h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-sm',
                          disabled: Boolean(state.busyKey),
                          onClick: () => deleteSceneAction(sc.id, activeExtProfile),
                        },
                        t.scenesDeleteBtn,
                      )
                    : null,
                ),
              ),
            )
          }),
        )
      : null,
    state.scenePreview
      ? h(
          'div',
          { className: 'dshg-preview-box' },
          h(
            'div',
            { className: 'dshg-row' },
            h(
              'strong',
              { style: { fontSize: 11.5 } },
              t.scenesPreviewHeader(
                state.scenePreview.scene ? translateSceneMeta(state.scenePreview.scene, state.lang).name : '',
                (state.scenePreview.pluginChanges || []).length,
                (state.scenePreview.mcpChanges || []).length,
                (state.scenePreview.skillChanges || []).length,
              ),
            ),
            h(
              'button',
              {
                type: 'button',
                className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
                disabled: Boolean(state.busyKey || state.scenePreview.totalChanges === 0),
                onClick: () => applySceneAction(state.scenePreview.scene.id, activeExtProfile),
              },
              t.scenesConfirmApply,
            ),
          ),
          ...[
            ...(state.scenePreview.pluginChanges || []).map((c) => {
              const onTxt = state.lang === 'en' ? 'On' : '开'
              const offTxt = state.lang === 'en' ? 'Off' : '关'
              const label = state.lang === 'en' ? 'Plugin' : '插件'
              return `${label} ${c.name}: ${c.currentEnabled ? onTxt : offTxt} -> ${c.targetEnabled ? onTxt : offTxt}`
            }),
            ...(state.scenePreview.mcpChanges || []).map((c) => {
              const onTxt = state.lang === 'en' ? 'On' : '开'
              const offTxt = state.lang === 'en' ? 'Off' : '关'
              return `MCP ${c.serverName}: ${c.currentEnabled ? onTxt : offTxt} -> ${c.targetEnabled ? onTxt : offTxt}`
            }),
            ...(state.scenePreview.skillChanges || []).map((c) => {
              const onTxt = state.lang === 'en' ? 'On' : '开'
              const offTxt = state.lang === 'en' ? 'Off' : '关'
              const label = state.lang === 'en' ? 'Skill' : '技能'
              return `${label} ${c.name}: ${c.currentModelVisible ? onTxt : offTxt} -> ${c.targetModelVisible ? onTxt : offTxt}`
            }),
          ]
            .slice(0, 12)
            .map((line, i) => h('div', { key: `${i}-${line}`, className: 'dshg-mono' }, line)),
        )
      : null,
  ),

  h(
    'div',
    { className: 'dshg-toolbar' },
    h(
      'div',
      { className: 'dshg-search-wrap' },
      h('span', { className: 'dshg-search-ico' }, h(SearchIcon, { size: 13 })),
      h('input', {
        type: 'search',
        className: 'dshg-input with-ico',
        value: state.search,
        placeholder: t.searchPlaceholder,
        onChange: (e) => patch({ search: e.target.value }),
      }),
    ),
  ),

  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, `${t.mcpSectionTitle} (${filteredMcps.length})`),
      h(
        'button',
        {
          type: 'button',
          className: 'dshg-btn dshg-btn-sm',
          disabled: Boolean(state.busyKey || filteredMcps.length === 0),
          onClick: () => probeMcpsForProfile(activeExtProfile),
        },
        state.busyKey === 'probe-mcp' ? t.mcpProbingBtn : t.mcpProbeBtn,
      ),
    ),
    filteredMcps.length > 0
      ? h(
          'div',
          { className: 'dshg-list' },
          ...filteredMcps.map((m) => {
            const probe = state.mcpProbes[`${activeExtProfile}:${m.id}`] || null
            const probeTone = probe
              ? probe.status === 'disabled' || probe.status === 'remote_skipped'
                ? 'muted'
                : probe.healthy
                  ? 'ok'
                  : 'warn'
              : null
            const editingTimeout = state.editMcpId === m.id

            return h(
              'div',
              { key: m.id, className: 'dshg-item' },
              h(
                'div',
                { className: 'dshg-item-row' },
                h(
                  'div',
                  { className: 'dshg-item-main' },
                  h(
                    'div',
                    { className: 'dshg-item-title' },
                    h('span', null, m.serverName),
                    h('span', { className: 'dshg-pill' }, m.transport),
                    h('span', { className: 'dshg-pill' }, `${m.toolCallTimeoutMs || 60000}ms`),
                    probe
                      ? h(
                          'span',
                          { className: 'dshg-badge', 'data-tone': probeTone, title: probe.detail },
                          probe.status === 'reachable'
                            ? `${probe.latencyMs}ms OK`
                            : probe.status,
                        )
                      : null,
                  ),
                  h('div', { className: 'dshg-mono' }, m.command || m.url || m.id),
                  probe && !probe.healthy
                    ? h('div', { style: { fontSize: 10.5, color: '#d97706' } }, probe.detail)
                    : null,
                ),
                h(
                  'div',
                  { className: 'dshg-actions' },
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      onClick: () =>
                        patch({
                          editMcpId: editingTimeout ? '' : m.id,
                          draftMcpTimeout: String(m.toolCallTimeoutMs || 60000),
                        }),
                    },
                    editingTimeout ? t.closeBtn : t.mcpTimeoutBtn,
                  ),
                  h(ToggleSwitch, {
                    on: m.enabled,
                    busy: state.busyKey === `toggle-${m.id}`,
                    title: m.serverName,
                    onToggle: () =>
                      postAction(
                        '/toggle-entry',
                        { target: activeExtProfile, id: m.id, disabled: m.enabled },
                        `toggle-${m.id}`,
                        (res) => res.restartHint,
                      ),
                  }),
                ),
              ),
              editingTimeout
                ? h(
                    'div',
                    { className: 'dshg-drawer' },
                    h('div', { className: 'dshg-sec-sub' }, t.mcpTimeoutHint),
                    h(
                      'div',
                      { className: 'dshg-drawer-row' },
                      h('input', {
                        type: 'number',
                        min: 5000,
                        max: 600000,
                        step: 5000,
                        className: 'dshg-input',
                        value: state.draftMcpTimeout,
                        onChange: (e) => patch({ draftMcpTimeout: e.target.value }),
                      }),
                      h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                          disabled: Boolean(state.busyKey),
                          onClick: async () => {
                            const ms = Number(state.draftMcpTimeout)
                            const res = await postAction(
                              '/mcp/timeout',
                              { target: activeExtProfile, id: m.id, timeoutMs: ms },
                              `timeout-${m.id}`,
                              (r, copy) => copy.mcpTimeoutToast(m.serverName, r.toolCallTimeoutMs),
                            )
                            if (res && res.ok) patch({ editMcpId: '' })
                          },
                        },
                        t.mcpTimeoutSave,
                      ),
                    ),
                  )
                : null,
            )
          }),
        )
      : h('div', { className: 'dshg-sec-sub' }, t.mcpEmpty),
  ),

  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, t.pluginsSectionTitle),
      h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, t.badgeAllCount(filteredPlugins.length, extTrack.plugins.length)),
    ),
    filteredPlugins.length > 0
      ? h(
          'div',
          { className: 'dshg-list' },
          ...filteredPlugins.map((p) =>
            h(
              'div',
              { key: p.name, className: 'dshg-item' },
              h(
                'div',
                { className: 'dshg-item-row' },
                h(
                  'div',
                  { className: 'dshg-item-main' },
                  h(
                    'div',
                    { className: 'dshg-item-title' },
                    h('span', null, p.name),
                    p.isSelf
                      ? h('span', { className: 'dshg-badge', 'data-tone': 'blue' }, t.badgeSelf)
                      : p.isCore
                        ? h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, t.badgeCore)
                        : h('span', { className: 'dshg-badge', 'data-tone': p.enabled ? 'ok' : 'warn' }, p.enabled ? t.badgeEnabled : t.badgeDisabled),
                  ),
                  h('div', { className: 'dshg-mono' }, `${p.primaryId}${p.version ? ` · v${p.version}` : ''}`),
                ),
                h(ToggleSwitch, {
                  on: p.enabled,
                  disabled: !p.canToggle,
                  busy: state.busyKey === `toggle-${p.primaryId}`,
                  title: p.name,
                  onToggle: () =>
                    postAction(
                      '/toggle-entry',
                      { target: activeExtProfile, id: p.primaryId, disabled: p.enabled },
                      `toggle-${p.primaryId}`,
                      (res) => res.restartHint,
                    ),
                }),
              ),
            ),
          ),
        )
      : h('div', { className: 'dshg-sec-sub' }, t.pluginsEmpty),
  ),

  h(BoundaryDisclosure, {
    summary: t.boundaryPluginsSummary,
    p1: t.boundaryPluginsP1,
    p2: t.boundaryPluginsP2,
    isWin,
    installerUrl,
    releaseUrl,
    t,
  }),
)
}
