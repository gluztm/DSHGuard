import { BUILTIN_SCENES, INSTALLER_URL, PACKAGE_VERSION, RELEASE_URL, REPO_URL, applyScene, createSnapshot, deleteCustomScene, inspectHealth, inspectLogRadar, inspectModelRouting, inspectSecurityBaseline, inspectSnapshots, listScenes, loadCustomScenes, locateGuardInstallation, openGuard, pinSnapshot, previewSceneApply, probeMcpServers, repairBrokenModuleLinks, resolveDshHome, restoreSnapshotConfig, saveCustomScene, togglePatchEntry, toggleSkillVisibility, updateMcpTimeout, upsertCredentialKey, writeHealthSummaryProjection } from '../inspector.mjs'
import { API_BASE, isRequestAllowed, makeGetRoute, makePostRoute, resolveRouteTarget, sendJson } from './helpers.mjs'

export function buildCoreRoutes(ctx, hostProfile, guardService = null) {
  return [
    {
      kind: 'exact',
      auth: 'required',
      path: `${API_BASE}/overview`,
      handler: async (req, res, peer) => {
        if (!isRequestAllowed(ctx, req, res, peer)) return
        const method = String((req && req.method) || 'GET').toUpperCase()
        if (method !== 'GET' && method !== 'HEAD') {
          sendJson(res, 405, { ok: false, error: 'method_not_allowed' })
          return
        }
        try {
          // Server-side env vars only (DSH_HOME / DSHGUARD_HOME); never accept path params from HTTP requests.
          const dshHome = resolveDshHome()
          const health = inspectHealth({ dshHome, activeProfile: hostProfile, ctx })
          const snapshots = inspectSnapshots({ dshHome, target: hostProfile, limit: 25 })
          const customScenes = loadCustomScenes(dshHome)
          const radar = inspectLogRadar(dshHome, { hours: 24, maxGroups: 5 })
          const routing = inspectModelRouting(dshHome, { target: hostProfile, ctx })
          const baseline = inspectSecurityBaseline(dshHome, { target: hostProfile, ctx })
          let contractSummary = { pendingPlans: 0, openTickets: 0, summaryUpdatedAt: null }
          try {
            const proj = writeHealthSummaryProjection(dshHome, {
              target: hostProfile,
              health,
              routing,
              baseline,
              radar,
              ctx,
            })
            contractSummary = {
              pendingPlans: proj.summary.contract?.pendingPlans || 0,
              openTickets: proj.summary.contract?.openTickets || 0,
              summaryUpdatedAt: proj.summary.generatedAt || null,
            }
          } catch {
            // Best-effort summary projection refresh.
          }
          sendJson(res, 200, {
            ok: true,
            version: PACKAGE_VERSION,
            activeProfile: health.activeProfile,
            platform: process.platform,
            installerUrl: INSTALLER_URL,
            releaseUrl: RELEASE_URL,
            repoUrl: REPO_URL,
            sceneCount: BUILTIN_SCENES.length + customScenes.length,
            logRadarSummary: {
              hoursWindow: radar.hoursWindow,
              scannedFiles: radar.scannedFiles,
              errorCount: radar.errorCount,
              warnCount: radar.warnCount,
              uniqueCount: radar.uniqueCount,
            },
            routingSummary: routing.summary,
            baselineSummary: {
              posture: baseline.posture,
              highCount: baseline.counts.high,
              warnCount: baseline.counts.warn,
              passCount: baseline.counts.pass,
            },
            contractSummary,
            chiefBridge: guardService ? guardService.getBridgeStatus() : null,
            health,
            snapshots,
            checkedAt: Date.now(),
          })
        } catch (err) {
          sendJson(res, 500, {
            ok: false,
            error: err && err.message ? String(err.message) : 'internal_error',
          })
        }
      },
    },

    makePostRoute(ctx, '/open', async () => {
      const res = openGuard({ launch: true })
      return {
        ok: true,
        platform: process.platform,
        ...res,
      }
    }),

    makePostRoute(ctx, '/snapshots/create', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const reason = typeof body.reason === 'string' ? body.reason.slice(0, 120) : ''
      return createSnapshot(resolveDshHome(), target, 'manual', reason)
    }),

    makePostRoute(ctx, '/snapshots/restore-config', async (body) => {
      const snapshotId = typeof body.snapshotId === 'string' ? body.snapshotId.trim() : ''
      const res = restoreSnapshotConfig(resolveDshHome(), locateGuardInstallation(), snapshotId)
      if (res && res.ok !== false) guardService?.invalidate('snapshots.restore')
      return res
    }),

    makePostRoute(ctx, '/snapshots/pin', async (body) => {
      const snapshotId = typeof body.snapshotId === 'string' ? body.snapshotId.trim() : ''
      const pinned = Boolean(body.pinned)
      const pinLabel = typeof body.pinLabel === 'string' ? body.pinLabel : ''
      return pinSnapshot(resolveDshHome(), snapshotId, pinned, pinLabel)
    }),

    makePostRoute(ctx, '/toggle-entry', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const id = typeof body.id === 'string' ? body.id.trim() : ''
      const disabled = Boolean(body.disabled)
      const res = togglePatchEntry(resolveDshHome(), target, id, disabled, locateGuardInstallation())
      if (res && res.ok !== false) guardService?.invalidate('entry.toggle')
      return res
    }),

    makePostRoute(ctx, '/repair-links', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const res = repairBrokenModuleLinks(resolveDshHome(), target)
      if (res && res.ok !== false) guardService?.invalidate('links.repair')
      return res
    }),

    makePostRoute(ctx, '/mcp/probe', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const health = inspectHealth({ activeProfile: target, ctx })
      return await probeMcpServers(resolveDshHome(), health.extensions, target)
    }),

    makePostRoute(ctx, '/mcp/timeout', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const id = typeof body.id === 'string' ? body.id.trim() : ''
      const res = updateMcpTimeout(resolveDshHome(), target, id, body.timeoutMs, locateGuardInstallation())
      if (res && res.ok !== false) guardService?.invalidate('mcp.timeout')
      return res
    }),

    makePostRoute(ctx, '/skills/toggle', async (body) => {
      const skillId = typeof body.skillId === 'string' ? body.skillId.trim() : ''
      const changes = {}
      if (typeof body.modelVisible === 'boolean') changes.modelVisible = body.modelVisible
      if (typeof body.userInvocable === 'boolean') changes.userInvocable = body.userInvocable
      const expectedFingerprint = typeof body.fingerprint === 'string' ? body.fingerprint : undefined
      const res = toggleSkillVisibility(resolveDshHome(), skillId, changes, { expectedFingerprint, activeProfile: hostProfile })
      if (res && res.ok !== false) guardService?.invalidate('skills.toggle')
      return res
    }),

    makePostRoute(ctx, '/credential-key', async (body) => {
      const key = typeof body.key === 'string' ? body.key : ''
      const value = typeof body.value === 'string' ? body.value : ''
      const res = upsertCredentialKey(resolveDshHome(), key, value)
      if (!res.ok) return res
      // Strict one-way write: never echo secret value or partial characters back over HTTP.
      return {
        ok: true,
        key: res.key,
        path: res.path,
        created: Boolean(res.created),
      }
    }),

    makeGetRoute(ctx, '/scenes', async (searchParams) => {
      const target = resolveRouteTarget(searchParams.get('target'), hostProfile) || hostProfile
      return listScenes(resolveDshHome(), { target, guard: locateGuardInstallation(), ctx })
    }),

    makePostRoute(ctx, '/scenes/preview', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const sceneId = typeof body.sceneId === 'string' ? body.sceneId.trim() : ''
      return previewSceneApply(resolveDshHome(), sceneId, { target, guard: locateGuardInstallation(), ctx })
    }),

    makePostRoute(ctx, '/scenes/apply', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const sceneId = typeof body.sceneId === 'string' ? body.sceneId.trim() : ''
      const res = applyScene(resolveDshHome(), sceneId, {
        target,
        dryRun: body.dryRun === true,
        guard: locateGuardInstallation(),
        ctx,
      })
      if (res && res.ok !== false && body.dryRun !== true) guardService?.invalidate('scenes.apply')
      return res
    }),

    makePostRoute(ctx, '/scenes/save', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      return saveCustomScene(resolveDshHome(), body, { target, guard: locateGuardInstallation(), ctx })
    }),

    makePostRoute(ctx, '/scenes/delete', async (body) => {
      const sceneId = typeof body.sceneId === 'string' ? body.sceneId.trim() : ''
      return deleteCustomScene(resolveDshHome(), sceneId)
    }),

  ]
}
