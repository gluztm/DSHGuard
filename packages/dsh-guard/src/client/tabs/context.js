import { ToggleSwitch } from '../components/common.js'
import { SearchIcon } from '../components/icons.js'
import { translateContextRec, translatePromptLabel, translateSkillSource } from '../i18n/index.js'
import { h } from '../react-runtime.js'
import { postAction } from '../runtime/api-core.js'
import { patch } from '../runtime/store.js'

export function renderContextTab(ctx) {
  const {
    state,
    t,
    data,
    profileLabel,
    contextAudit,
    activeCtxProfile,
    levelLabel,
    levelTone,
    filteredSkills,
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
      { className: 'dshg-list' },
      ...(contextAudit.recommendations || []).map((rec, idx) =>
        h('div', { key: idx, className: 'dshg-item', style: { fontSize: 11 } }, translateContextRec(rec, state.lang)),
      ),
    ),
  ),

  h(
    'div',
    { className: 'dshg-card' },
    h('div', { className: 'dshg-sec-head' }, h('span', null, t.contextPromptsTitle)),
    h(
      'div',
      { className: 'dshg-list' },
      ...((activeCtxProfile.prompts && activeCtxProfile.prompts.files) || []).map((f) =>
        h(
          'div',
          { key: f.id, className: 'dshg-row' },
          h('span', { className: 'dshg-mono' }, translatePromptLabel(f.label, state.lang)),
          h(
            'span',
            { className: 'dshg-badge', 'data-tone': f.exists ? 'muted' : 'ok' },
            f.exists ? t.promptsBytes(f.bytes, f.estTokens) : t.absent,
          ),
        ),
      ),
    ),
  ),

  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, t.contextSkillsTitle),
      h(
        'span',
        { className: 'dshg-badge', 'data-tone': 'blue' },
        t.badgeAllCount(contextAudit.skills?.modelVisibleCount || 0, contextAudit.skills?.total || 0),
      ),
    ),
    h(
      'div',
      { className: 'dshg-search-wrap' },
      h('span', { className: 'dshg-search-ico' }, h(SearchIcon, { size: 13 })),
      h('input', {
        type: 'search',
        className: 'dshg-input with-ico',
        value: state.skillSearch,
        placeholder: t.contextSkillSearch,
        onChange: (e) => patch({ skillSearch: e.target.value }),
      }),
    ),
    filteredSkills.length > 0
      ? h(
          'div',
          { className: 'dshg-list' },
          ...filteredSkills.map((sk) =>
            h(
              'div',
              { key: sk.id, className: 'dshg-item' },
              h(
                'div',
                { className: 'dshg-item-row' },
                h(
                  'div',
                  { className: 'dshg-item-main' },
                  h(
                    'div',
                    { className: 'dshg-item-title' },
                    h('span', null, sk.name),
                    h('span', { className: 'dshg-pill' }, translateSkillSource(sk.sourceLabel, state.lang)),
                    h('span', { className: 'dshg-pill' }, `~${sk.estTokens} tok`),
                    !sk.writable
                      ? h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, t.skillReadOnly)
                      : null,
                  ),
                  sk.description ? h('div', { className: 'dshg-sec-sub' }, sk.description) : null,
                ),
              ),
              sk.writable
                ? h(
                    'div',
                    { className: 'dshg-actions', style: { justifyContent: 'space-between', marginTop: 2 } },
                    h(
                      'div',
                      { className: 'dshg-actions' },
                      h('span', { className: 'dshg-sec-sub' }, t.skillModelVis),
                      h(ToggleSwitch, {
                        on: sk.modelVisible,
                        busy: state.busyKey === `skill-${sk.id}`,
                        title: `${sk.name} model visibility`,
                        onToggle: () =>
                          postAction(
                            '/skills/toggle',
                            { skillId: sk.id, modelVisible: !sk.modelVisible, fingerprint: sk.fingerprint },
                            `skill-${sk.id}`,
                            (_r, copy) => copy.skillModelToast(sk.name),
                          ),
                      }),
                    ),
                    h(
                      'div',
                      { className: 'dshg-actions' },
                      h('span', { className: 'dshg-sec-sub' }, t.skillCmdVis),
                      h(ToggleSwitch, {
                        on: sk.userInvocable,
                        busy: state.busyKey === `skill-${sk.id}`,
                        title: `${sk.name} command visibility`,
                        onToggle: () =>
                          postAction(
                            '/skills/toggle',
                            { skillId: sk.id, userInvocable: !sk.userInvocable, fingerprint: sk.fingerprint },
                            `skill-${sk.id}`,
                            (_r, copy) => copy.skillCmdToast(sk.name),
                          ),
                      }),
                    ),
                  )
                : null,
            ),
          ),
        )
      : h('div', { className: 'dshg-sec-sub' }, t.contextSkillsEmpty),
  ),
)
}
