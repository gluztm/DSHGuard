import { GuardErrorBoundary } from './components/common.js'
import { ExternalIcon, GuardIcon, RefreshIcon } from './components/icons.js'
import { INSTALLER_FALLBACK, RELEASES_ALL_URL, RELEASE_FALLBACK, REPO_FALLBACK } from './constants.js'
import { COPY } from './i18n/index.js'
import { React, h } from './react-runtime.js'
import { fetchOverview, launchGuardDesktop } from './runtime/api-core.js'
import { fetchOpsBundle, fetchRouting, fetchScenes } from './runtime/api-ops.js'
import { fetchUsage } from './runtime/api-usage.js'
import { formatTimeShort } from './runtime/formatters.js'
import { patch, store, useStore } from './runtime/store.js'
import { ensureStyles } from './styles/index.js'
import { renderContextTab } from './tabs/context.js'
import { renderCredsTab } from './tabs/creds.js'
import { renderOpsTab } from './tabs/ops.js'
import { renderOverviewTab } from './tabs/overview.js'
import { renderPluginsTab } from './tabs/plugins.js'
import { renderSnapshotsTab } from './tabs/snapshots.js'
import { renderUsageTab } from './tabs/usage.js'

export function GuardPanelInner(props) {
  ensureStyles()
  const state = useStore()
  const t = COPY[state.lang] || COPY.zh

  React.useEffect(() => {
    if (!store.data && !store.loading) {
      fetchOverview(false)
    }
  }, [])

  React.useEffect(() => {
    if (!state.data) return
    const prof = state.data.activeProfile || (state.data.health && state.data.health.activeProfile) || 'web'
    if (state.tab === 'plugins' && !state.scenesLoaded && !state.busyKey) {
      fetchScenes(prof)
    } else if (state.tab === 'usage' && !state.usageLoaded && !state.busyKey) {
      fetchUsage(state.usageRange, state.usageProject, false)
    } else if (state.tab === 'creds' && !state.routingLoaded && !state.busyKey) {
      fetchRouting(prof)
    } else if (state.tab === 'ops' && !state.opsLoaded && !state.busyKey) {
      fetchOpsBundle()
    }
  }, [state.data, state.tab, state.scenesLoaded, state.usageLoaded, state.routingLoaded, state.opsLoaded])

  const data = state.data
  const health = (data && data.health) || null
  const snapshots = (data && data.snapshots) || (health && health.snapshots) || { total: 0, snapshots: [] }
  const guard = (health && health.guard) || { installed: false }
  const isWin = ((data && data.platform) || (health && health.platform) || '') === 'win32'
  const installerUrl = (data && data.installerUrl) || INSTALLER_FALLBACK
  const releaseUrl = (data && data.releaseUrl) || RELEASE_FALLBACK
  const repoUrl = (data && data.repoUrl) || REPO_FALLBACK

  const activeProfile = (data && data.activeProfile) || (health && health.activeProfile) || 'web'
  const profileLabel = (name) => (name === 'desktop' ? t.desktopTrack : t.webTrack)

  const currentProf =
    (health && health.profiles && health.profiles[activeProfile]) ||
    (health && health.profile) || {
      exists: false,
      totalDependencies: 0,
      thirdPartyCount: 0,
      mcpCount: 0,
      disabledEntryCount: 0,
      brokenLinkCount: 0,
      brokenLinks: [],
    }
  const credentials = (health && health.credentials) || { present: false, count: 0, keys: [] }
  const providers = Array.isArray(health && health.providers) ? health.providers : []
  const issues = Array.isArray(health && health.issues) ? health.issues : []
  const healthy = health ? Boolean(health.healthy) : true

  const activeExtProfile = activeProfile
  const extTrack = (health && health.extensions && health.extensions[activeProfile]) || {
    plugins: [], mcpServers: [],
  }

  const query = state.search.trim().toLowerCase()
  const filteredMcps = extTrack.mcpServers.filter((m) =>
    !query ||
    String(m.serverName || '').toLowerCase().includes(query) ||
    String(m.id || '').toLowerCase().includes(query),
  )
  const filteredPlugins = extTrack.plugins.filter((p) =>
    !query ||
    String(p.name || '').toLowerCase().includes(query) ||
    String(p.primaryId || '').toLowerCase().includes(query),
  )

  const totalExtCount = (currentProf.thirdPartyCount || 0) + (currentProf.mcpCount || 0)
  const credsSummaryVal = `${credentials.count || 0} / ${providers.length}`
  const brokenLinks = Array.isArray(currentProf.brokenLinks) ? currentProf.brokenLinks : []
  const totalBrokenLinks = currentProf.brokenLinkCount || brokenLinks.length || 0

  const contextAudit = (health && health.contextAudit) || {
    profiles: [],
    skills: { total: 0, writableCount: 0, modelVisibleCount: 0, userInvocableCount: 0, skills: [] },
    recommendations: [],
  }
  const ctxProfiles = Array.isArray(contextAudit.profiles) ? contextAudit.profiles : []
  const activeCtxProfile =
    ctxProfiles.find((p) => p.profile === activeProfile) ||
    ctxProfiles[0] || {
      profile: activeProfile,
      level: 'light',
      estimatedBaseTokens: 0,
      enabledPlugins: 0,
      totalThirdPartyPlugins: 0,
      enabledMcps: 0,
      totalMcps: 0,
      modelVisibleSkills: 0,
      prompts: { files: [], alwaysInjectedBytes: 0, alwaysInjectedTokens: 0 },
    }
  const levelLabel = (lv) =>
    lv === 'heavy' ? t.contextLevelHeavy : lv === 'moderate' ? t.contextLevelModerate : t.contextLevelLight
  const levelTone = (lv) => (lv === 'heavy' ? 'warn' : lv === 'moderate' ? 'blue' : 'ok')
  const auditLog = Array.isArray(health && health.auditLog) ? health.auditLog : []

  const skillQuery = state.skillSearch.trim().toLowerCase()
  const allSkills = Array.isArray(contextAudit.skills && contextAudit.skills.skills) ? contextAudit.skills.skills : []
  const filteredSkills = allSkills.filter((sk) =>
    !skillQuery ||
    String(sk.name || '').toLowerCase().includes(skillQuery) ||
    String(sk.sourceLabel || '').toLowerCase().includes(skillQuery) ||
    String(sk.description || '').toLowerCase().includes(skillQuery),
  )

  const syncSource = state.syncSource || activeProfile
  const syncTarget = state.syncTarget || (syncSource === 'desktop' ? 'web' : 'desktop')
  const scenesList = Array.isArray(state.scenesData && state.scenesData.scenes) ? state.scenesData.scenes : []

  const tabCtx = {
    state,
    t,
    data,
    health,
    snapshots,
    guard,
    isWin,
    installerUrl,
    releaseUrl,
    repoUrl,
    activeProfile,
    profileLabel,
    currentProf,
    credentials,
    providers,
    issues,
    healthy,
    activeExtProfile,
    extTrack,
    query,
    filteredMcps,
    filteredPlugins,
    totalExtCount,
    credsSummaryVal,
    brokenLinks,
    totalBrokenLinks,
    contextAudit,
    ctxProfiles,
    activeCtxProfile,
    levelLabel,
    levelTone,
    auditLog,
    skillQuery,
    allSkills,
    filteredSkills,
    syncSource,
    syncTarget,
    scenesList,
  }

  return h(
    'div',
    { className: 'dshg-wrap', 'data-variant': (props && props.variant) || 'dock' },
    // Clean Header (zero install-nudge CTA when EXE is missing)
    h(
      'div',
      { className: 'dshg-header' },
      h(
        'div',
        { className: 'dshg-brand' },
        h('div', { className: 'dshg-logo' }, h(GuardIcon, { size: 16 })),
        h(
          'div',
          { className: 'dshg-title-box' },
          h(
            'div',
            { className: 'dshg-title-row' },
            h('span', { className: 'dshg-title' }, t.brand),
            h('span', { className: 'dshg-ver' }, t.versionPill),
          ),
          h('div', { className: 'dshg-sub' }, t.subtitle),
        ),
      ),
      h(
        'div',
        { className: 'dshg-actions' },
        guard.installed
          ? h(
              'button',
              {
                type: 'button',
                className: 'dshg-btn',
                disabled: Boolean(state.busyKey),
                onClick: launchGuardDesktop,
              },
              h(ExternalIcon, { size: 12 }),
              h('span', null, state.busyKey === 'open-desktop' ? t.launchingBtn : t.openDesktopBtn),
            )
          : null,
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-icon',
            title: t.refresh,
            disabled: state.loading,
            onClick: () => {
              patch({ scenesLoaded: false, opsLoaded: false, routingLoaded: false, usageLoaded: false, cardFeedback: {} })
              fetchOverview(true)
              if (store.tab === 'usage') fetchUsage(store.usageRange, store.usageProject, true)
            },
          },
          h(RefreshIcon, { size: 13, className: state.loading ? 'dshg-spin' : undefined }),
        ),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn',
            onClick: () => patch({ lang: state.lang === 'zh' ? 'en' : 'zh', notice: '', error: '', cardFeedback: {} }),
          },
          t.langSwitch,
        ),
      ),
    ),

    data && (state.error || state.notice)
      ? h(
          'div',
          { className: 'dshg-toast-sticky' },
          state.error
            ? h(
                'div',
                { className: 'dshg-error', style: { display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 } },
                h('span', null, state.error),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    style: { padding: '1px 6px', minHeight: 0 },
                    onClick: () => patch({ error: '' }),
                  },
                  '×',
                ),
              )
            : null,
          state.notice
            ? h(
                'div',
                { className: 'dshg-notice', style: { display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 } },
                h('span', null, state.notice),
                h(
                  'button',
                  {
                    type: 'button',
                    className: 'dshg-btn dshg-btn-sm',
                    style: { padding: '1px 6px', minHeight: 0 },
                    onClick: () => patch({ notice: '' }),
                  },
                  '×',
                ),
              )
            : null,
        )
      : null,

    // Status row
    data
      ? h(
          'div',
          { className: 'dshg-row' },
          h(
            'div',
            { className: 'dshg-actions', style: { gap: 6 } },
            h(
              'span',
              { className: 'dshg-badge', 'data-tone': 'blue' },
              h('span', { className: 'dshg-dot' }),
              profileLabel(activeProfile),
            ),
            h(
              'span',
              { className: 'dshg-badge', 'data-tone': healthy ? 'ok' : 'warn' },
              h('span', { className: 'dshg-dot' }),
              healthy ? t.healthy : t.unhealthy(issues.length),
            ),
          ),
          state.checkedAt
            ? h('span', { style: { fontSize: 11, color: 'var(--dshg-text-3)' } }, t.checkedAt(formatTimeShort(state.checkedAt)))
            : null,
        )
      : null,

    // Interactive 4-KPI Strip
    data
      ? h(
          'div',
          { className: 'dshg-kpi-strip' },
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-kpi',
              'data-active': state.tab === 'overview' ? 'true' : 'false',
              onClick: () => patch({ tab: 'overview' }),
            },
            h('span', { className: 'dshg-kpi-label' }, t.kpiHealth),
            h('span', { className: 'dshg-kpi-val' }, healthy ? t.kpiHealthOk : t.kpiHealthWarn(issues.length)),
          ),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-kpi',
              'data-active': state.tab === 'plugins' ? 'true' : 'false',
              onClick: () => patch({ tab: 'plugins' }),
            },
            h('span', { className: 'dshg-kpi-label' }, t.kpiExt),
            h('span', { className: 'dshg-kpi-val' }, String(totalExtCount)),
          ),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-kpi',
              'data-active': state.tab === 'creds' ? 'true' : 'false',
              onClick: () => patch({ tab: 'creds' }),
            },
            h('span', { className: 'dshg-kpi-label' }, t.kpiCreds),
            h('span', { className: 'dshg-kpi-val' }, credsSummaryVal),
          ),
          h(
            'button',
            {
              type: 'button',
              className: 'dshg-kpi',
              'data-active': state.tab === 'snapshots' ? 'true' : 'false',
              onClick: () => patch({ tab: 'snapshots' }),
            },
            h('span', { className: 'dshg-kpi-label' }, t.kpiSnaps),
            h('span', { className: 'dshg-kpi-val' }, String(snapshots.total || 0)),
          ),
        )
      : null,

    // Segmented 7-Tab Bar
    data
      ? h(
          'div',
          { className: 'dshg-seg' },
          ...[
            ['overview', t.tabOverview],
            ['usage', t.tabUsage],
            ['plugins', t.tabPlugins],
            ['context', t.tabContext],
            ['creds', t.tabCreds],
            ['ops', t.tabOps],
            ['snapshots', t.tabSnapshots],
          ].map(([id, label]) =>
            h(
              'button',
              {
                key: id,
                type: 'button',
                className: 'dshg-seg-btn',
                'data-active': state.tab === id ? 'true' : 'false',
                onClick: () => patch({ tab: id }),
              },
              label,
            ),
          ),
        )
      : null,

    !data && state.loading
      ? h('div', { className: 'dshg-card', style: { fontSize: 12, color: 'var(--dshg-text-2)' } }, t.loading)
      : null,

    !data && !state.loading && state.error
      ? h(
          'div',
          { className: 'dshg-empty' },
          h('strong', { style: { fontSize: 12.5 } }, t.loadFailedTitle),
          h('div', { style: { fontSize: 11.5 } }, t.loadFailedHint(state.error)),
          h('button', { type: 'button', className: 'dshg-btn', onClick: () => fetchOverview(true) }, t.retry),
        )
      : null,

    data && state.tab === 'overview' ? renderOverviewTab(tabCtx) : null,
    data && state.tab === 'usage' ? renderUsageTab(tabCtx) : null,
    data && state.tab === 'plugins' ? renderPluginsTab(tabCtx) : null,
    data && state.tab === 'context' ? renderContextTab(tabCtx) : null,
    data && state.tab === 'creds' ? renderCredsTab(tabCtx) : null,
    data && state.tab === 'ops' ? renderOpsTab(tabCtx) : null,
    data && state.tab === 'snapshots' ? renderSnapshotsTab(tabCtx) : null,

    h(
      'div',
      { className: 'dshg-footer' },
      h('span', null, t.footerNote),
      h(
        'div',
        { style: { display: 'flex', gap: 10 } },
        h('a', { href: RELEASES_ALL_URL, target: '_blank', rel: 'noopener noreferrer' }, 'Releases'),
        h('a', { href: repoUrl, target: '_blank', rel: 'noopener noreferrer' }, t.footerHome),
      ),
    ),
  )
}

export function GuardPanel(props) {
  return h(GuardErrorBoundary, null, h(GuardPanelInner, props || {}))
}

export function SidebarGuardTab() {
  return h(GuardPanel, { variant: 'dock' })
}

export function MainGuardPage() {
  return h(GuardPanel, { variant: 'main' })
}
