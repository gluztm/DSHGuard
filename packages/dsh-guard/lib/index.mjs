import {
  BLUEPRINT_KIND,
  BLUEPRINT_SCHEMA_VERSION,
  BLUEPRINT_SECTIONS,
  BUILTIN_SCENES,
  CACHE_RETENTION_VALUES,
  CHANGE_PLAN_KIND,
  CHANGE_PLAN_OPERATIONS,
  CONTRACT_SCHEMA_VERSION,
  DISABLED_MODEL_TAG,
  ESCALATION_TICKET_KIND,
  HEALTH_SUMMARY_KIND,
  INSTALLER_URL,
  PACKAGE_VERSION,
  RELEASE_URL,
  REPO_URL,
  SUPPORTED_PROTOCOLS,
  SYNC_SECTIONS,
  THINKING_LEVELS,
  TICKET_CATEGORIES,
  TICKET_PRIORITIES,
  TICKET_STATUSES,
  applyBlueprintImport,
  applyScene,
  createSnapshot,
  deleteCustomScene,
  detectActiveProfile,
  discoverProfiles,
  executeStorageCleanup,
  exportSanitizedBlueprint,
  formatBaselineText,
  formatBlueprintPlanText,
  formatContextAuditText,
  formatHealthText,
  formatLogRadarText,
  formatMcpProbeText,
  formatProfileDiffText,
  formatRoutingText,
  formatScenesText,
  formatSnapshotsText,
  formatStorageHygieneText,
  inspectContextAudit,
  inspectHealth,
  inspectLogRadar,
  inspectModelRouting,
  inspectProfileDiff,
  inspectSecurityBaseline,
  inspectSkills,
  inspectSnapshots,
  inspectStorageHygiene,
  listRecycleBatches,
  listScenes,
  loadCustomScenes,
  locateGuardInstallation,
  normalizeProfileTarget,
  openGuard,
  parsePiAiRoutingDoc,
  pinSnapshot,
  planBlueprintImport,
  planStorageCleanup,
  previewSceneApply,
  probeMcpServers,
  readAuditLog,
  redactLogLine,
  repairBrokenModuleLinks,
  resolveDshHome,
  restoreRecycleBatch,
  restoreSnapshotConfig,
  sanitizeUrlForDisplay,
  saveCustomScene,
  syncProfileSections,
  toggleModelEntry,
  togglePatchEntry,
  toggleSkillVisibility,
  tuneProviderRouting,
  updateMcpTimeout,
  upsertCredentialKey,
  validateBlueprint,
  validateProfileName,
  approveAndExecuteChangePlan,
  buildHealthSummaryProjection,
  cancelChangePlan,
  createChangePlan,
  createEscalationTicket,
  formatChangePlansText,
  formatHealthSummaryText,
  formatTicketsText,
  listChangePlans,
  listEscalationTickets,
  readHealthSummaryProjection,
  suggestEscalationTickets,
  updateEscalationTicket,
  writeHealthSummaryProjection,
} from './inspector.mjs'

let defineTool = (def) => def
try {
  const mod = await import('@deepseek-ai/dsh-tools')
  if (mod && typeof mod.defineTool === 'function') {
    defineTool = mod.defineTool
  }
} catch {
  // Standalone CLI / unit-test execution without @deepseek-ai/dsh-tools falls back cleanly.
}

const name = 'dsh-guard'
const API_BASE = '/api/dsh-guard'
const MAX_JSON_BYTES = 32768

function sendJson(res, status, value) {
  const body = JSON.stringify(value)
  res.statusCode = status
  res.setHeader('content-type', 'application/json; charset=utf-8')
  res.setHeader('cache-control', 'no-store')
  res.end(body)
}

function isRequestAllowed(ctx, req, res) {
  try {
    const connection = typeof ctx.get === 'function' ? ctx.get('connection') : null
    if (connection && typeof connection.requestRejection === 'function') {
      const rejection = connection.requestRejection({ headers: (req && req.headers) || {} })
      if (rejection) {
        sendJson(res, rejection, {
          ok: false,
          error: rejection === 401 ? 'unauthorized' : 'forbidden',
        })
        return false
      }
    }
  } catch {
    // Fallback to permissive when connection service is unavailable in local unit mocks.
  }
  return true
}

async function readJsonBody(req, maxBytes = MAX_JSON_BYTES) {
  if (req && req.body && typeof req.body === 'object' && !Buffer.isBuffer(req.body)) {
    return req.body
  }
  if (!req || typeof req.on !== 'function') {
    return {}
  }
  return await new Promise((resolve, reject) => {
    const chunks = []
    let total = 0
    let finished = false
    req.on('data', (chunk) => {
      if (finished) return
      const buf = Buffer.isBuffer(chunk) ? chunk : Buffer.from(String(chunk), 'utf8')
      total += buf.length
      if (total > maxBytes) {
        finished = true
        reject(Object.assign(new Error('payload_too_large'), { status: 413 }))
        return
      }
      chunks.push(buf)
    })
    req.on('end', () => {
      if (finished) return
      finished = true
      const raw = Buffer.concat(chunks).toString('utf8').trim()
      if (!raw) {
        resolve({})
        return
      }
      try {
        const parsed = JSON.parse(raw)
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
          reject(Object.assign(new Error('invalid_json_object'), { status: 400 }))
          return
        }
        resolve(parsed)
      } catch {
        reject(Object.assign(new Error('invalid_json'), { status: 400 }))
      }
    })
    req.on('error', (err) => {
      if (finished) return
      finished = true
      reject(err)
    })
  })
}

function makeGetRoute(ctx, routePath, handler) {
  return {
    path: `${API_BASE}${routePath}`,
    handler: async (req, res) => {
      if (!isRequestAllowed(ctx, req, res)) return
      const method = String((req && req.method) || 'GET').toUpperCase()
      if (method !== 'GET' && method !== 'HEAD') {
        sendJson(res, 405, { ok: false, error: 'method_not_allowed' })
        return
      }
      try {
        const parsedUrl = new URL(String((req && req.url) || routePath), 'http://127.0.0.1')
        const result = await handler(parsedUrl.searchParams, req)
        if (result && result.ok === false) {
          sendJson(res, 400, result)
          return
        }
        sendJson(res, 200, { ok: true, ...(result || {}) })
      } catch (err) {
        sendJson(res, 500, {
          ok: false,
          error: err && err.message ? String(err.message) : 'internal_error',
        })
      }
    },
  }
}

function makePostRoute(ctx, routePath, handler, options = {}) {
  const maxBytes = Number(options.maxBytes) > 0 ? Number(options.maxBytes) : MAX_JSON_BYTES
  return {
    path: `${API_BASE}${routePath}`,
    handler: async (req, res) => {
      if (!isRequestAllowed(ctx, req, res)) return
      const method = String((req && req.method) || '').toUpperCase()
      if (method !== 'POST') {
        sendJson(res, 405, { ok: false, error: 'method_not_allowed' })
        return
      }
      let body
      try {
        body = await readJsonBody(req, maxBytes)
      } catch (err) {
        sendJson(res, err && err.status ? err.status : 400, {
          ok: false,
          error: err && err.message ? String(err.message) : 'invalid_request_body',
        })
        return
      }
      try {
        const result = await handler(body)
        if (result && result.ok === false) {
          sendJson(res, 400, result)
          return
        }
        sendJson(res, 200, { ok: true, ...(result || {}) })
      } catch (err) {
        sendJson(res, 500, {
          ok: false,
          error: err && err.message ? String(err.message) : 'internal_error',
        })
      }
    },
  }
}

function resolveRouteTarget(rawTarget, defaultProfile) {
  if (rawTarget === undefined || rawTarget === null || rawTarget === '' || rawTarget === 'all') {
    return defaultProfile
  }
  return normalizeProfileTarget(String(rawTarget), null)
}

function buildRouteTable(ctx, activeProfile = detectActiveProfile({ ctx })) {
  const hostProfile = normalizeProfileTarget(activeProfile) || 'web'
  return [
    {
      path: `${API_BASE}/overview`,
      handler: async (req, res) => {
        if (!isRequestAllowed(ctx, req, res)) return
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
      return restoreSnapshotConfig(resolveDshHome(), locateGuardInstallation(), snapshotId)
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
      return togglePatchEntry(resolveDshHome(), target, id, disabled, locateGuardInstallation())
    }),

    makePostRoute(ctx, '/repair-links', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      return repairBrokenModuleLinks(resolveDshHome(), target)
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
      return updateMcpTimeout(resolveDshHome(), target, id, body.timeoutMs, locateGuardInstallation())
    }),

    makePostRoute(ctx, '/skills/toggle', async (body) => {
      const skillId = typeof body.skillId === 'string' ? body.skillId.trim() : ''
      const changes = {}
      if (typeof body.modelVisible === 'boolean') changes.modelVisible = body.modelVisible
      if (typeof body.userInvocable === 'boolean') changes.userInvocable = body.userInvocable
      const expectedFingerprint = typeof body.fingerprint === 'string' ? body.fingerprint : undefined
      return toggleSkillVisibility(resolveDshHome(), skillId, changes, { expectedFingerprint, activeProfile: hostProfile })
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
      return applyScene(resolveDshHome(), sceneId, {
        target,
        dryRun: body.dryRun === true,
        guard: locateGuardInstallation(),
        ctx,
      })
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

    makeGetRoute(ctx, '/profile-diff', async (searchParams) => {
      const source = resolveRouteTarget(searchParams.get('source'), hostProfile)
      const defaultOther = source === 'desktop' ? 'web' : 'desktop'
      const target = resolveRouteTarget(searchParams.get('target'), defaultOther)
      const rawSections = String(searchParams.get('sections') || '')
        .split(',')
        .map((s) => s.trim())
        .filter((s) => SYNC_SECTIONS.includes(s))
      return inspectProfileDiff(resolveDshHome(), {
        source,
        target,
        sections: rawSections.length > 0 ? rawSections : undefined,
        ctx,
      })
    }),

    makePostRoute(ctx, '/profile-sync', async (body) => {
      const source = normalizeProfileTarget(body.source, null)
      const target = normalizeProfileTarget(body.target, null)
      if (!source || !target) return { ok: false, error: 'source 与 target 仅支持 web 或 desktop' }
      const sections = Array.isArray(body.sections)
        ? body.sections.filter((s) => SYNC_SECTIONS.includes(s))
        : undefined
      const keys = Array.isArray(body.keys)
        ? body.keys.map((k) => String(k || '').trim()).filter(Boolean)
        : undefined
      return syncProfileSections(resolveDshHome(), {
        source,
        target,
        sections,
        keys,
        dryRun: body.dryRun === true,
        ctx,
      })
    }),

    makeGetRoute(ctx, '/storage', async () => {
      return inspectStorageHygiene(resolveDshHome())
    }),

    makePostRoute(ctx, '/storage/recycle', async (body) => {
      const buckets = Array.isArray(body.buckets)
        ? body.buckets.map((b) => String(b || '').trim()).filter(Boolean)
        : undefined
      const minAgeDays = body.minAgeDays !== undefined ? Number(body.minAgeDays) : 0
      return executeStorageCleanup(resolveDshHome(), {
        buckets,
        minAgeDays,
        dryRun: body.dryRun === true,
      })
    }),

    makePostRoute(ctx, '/storage/restore', async (body) => {
      const batchId = typeof body.batchId === 'string' ? body.batchId.trim() : ''
      return restoreRecycleBatch(resolveDshHome(), batchId, {
        overwrite: body.overwrite === true,
      })
    }),

    makeGetRoute(ctx, '/logs/radar', async (searchParams) => {
      const hours = searchParams.get('hours') ? Number(searchParams.get('hours')) : 168
      const maxGroups = searchParams.get('maxGroups') ? Number(searchParams.get('maxGroups')) : 25
      return inspectLogRadar(resolveDshHome(), { hours, maxGroups })
    }),

    makeGetRoute(ctx, '/routing', async (searchParams) => {
      const target = resolveRouteTarget(searchParams.get('target'), hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      return inspectModelRouting(resolveDshHome(), { target, ctx })
    }),

    makePostRoute(ctx, '/routing/model-toggle', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      return toggleModelEntry(resolveDshHome(), {
        target,
        providerId: typeof body.providerId === 'string' ? body.providerId : '',
        modelId: typeof body.modelId === 'string' ? body.modelId : '',
        disabled: Boolean(body.disabled),
        dryRun: body.dryRun === true,
        ctx,
      })
    }),

    makePostRoute(ctx, '/routing/tune', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      return tuneProviderRouting(resolveDshHome(), {
        target,
        providerId: typeof body.providerId === 'string' ? body.providerId : '',
        reasoning: body.reasoning,
        cacheRetention: body.cacheRetention,
        dryRun: body.dryRun === true,
        ctx,
      })
    }),

    makeGetRoute(ctx, '/baseline', async (searchParams) => {
      const raw = String(searchParams.get('target') || '').trim().toLowerCase()
      const target = raw === 'all' ? 'all' : resolveRouteTarget(raw, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web、desktop 或 all' }
      return inspectSecurityBaseline(resolveDshHome(), { target, ctx })
    }),

    makeGetRoute(ctx, '/blueprint/export', async (searchParams) => {
      const target = resolveRouteTarget(searchParams.get('target'), hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const saveToFile = searchParams.get('save') === '1' || searchParams.get('save') === 'true'
      return exportSanitizedBlueprint(resolveDshHome(), { target, saveToFile, ctx })
    }),

    makePostRoute(
      ctx,
      '/blueprint/preview',
      async (body) => {
        const target = resolveRouteTarget(body.target, hostProfile)
        if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
        const sections = Array.isArray(body.sections)
          ? body.sections.filter((s) => BLUEPRINT_SECTIONS.includes(s))
          : undefined
        return planBlueprintImport(resolveDshHome(), body.blueprint, {
          target,
          sections,
          overwrite: body.overwrite === true,
          ctx,
        })
      },
      { maxBytes: 262144 },
    ),

    makePostRoute(
      ctx,
      '/blueprint/import',
      async (body) => {
        const target = resolveRouteTarget(body.target, hostProfile)
        if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
        const sections = Array.isArray(body.sections)
          ? body.sections.filter((s) => BLUEPRINT_SECTIONS.includes(s))
          : undefined
        return applyBlueprintImport(resolveDshHome(), body.blueprint, {
          target,
          sections,
          overwrite: body.overwrite === true,
          dryRun: body.dryRun === true,
          ctx,
        })
      },
      { maxBytes: 262144 },
    ),

    makeGetRoute(ctx, '/contract/summary', async (searchParams) => {
      const target = resolveRouteTarget(searchParams.get('target'), hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const dshHome = resolveDshHome()
      const refresh = searchParams.get('refresh') !== '0'
      if (!refresh) {
        const cached = readHealthSummaryProjection(dshHome)
        if (cached.ok) return cached
      }
      return writeHealthSummaryProjection(dshHome, { target, ctx })
    }),

    makeGetRoute(ctx, '/contract/plans', async (searchParams) => {
      const status = searchParams.get('status') || undefined
      const limit = searchParams.get('limit') ? Number(searchParams.get('limit')) : undefined
      return listChangePlans(resolveDshHome(), { status, limit })
    }),

    makePostRoute(ctx, '/contract/plans/create', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      return createChangePlan(
        resolveDshHome(),
        {
          operation: body.operation,
          target,
          params: body.params,
          reason: body.reason,
          requestedBy: body.requestedBy || 'companion-ui',
          ttlHours: body.ttlHours,
        },
        { ctx },
      )
    }),

    makePostRoute(ctx, '/contract/plans/approve', async (body) => {
      return approveAndExecuteChangePlan(resolveDshHome(), body.planId, {
        approvedBy: body.approvedBy || 'user',
        ctx,
      })
    }),

    makePostRoute(ctx, '/contract/plans/cancel', async (body) => {
      return cancelChangePlan(resolveDshHome(), body.planId, {
        cancelledBy: body.cancelledBy || 'user',
        reason: body.reason,
      })
    }),

    makeGetRoute(ctx, '/contract/tickets', async (searchParams) => {
      const dshHome = resolveDshHome()
      const target = resolveRouteTarget(searchParams.get('target'), hostProfile) || hostProfile
      const status = searchParams.get('status') || undefined
      const limit = searchParams.get('limit') ? Number(searchParams.get('limit')) : undefined
      const listed = listEscalationTickets(dshHome, { status, limit })
      const sugg = suggestEscalationTickets(dshHome, { target, ctx })
      return {
        ...listed,
        suggestions: sugg.suggestions || [],
      }
    }),

    makePostRoute(ctx, '/contract/tickets/create', async (body) => {
      return createEscalationTicket(
        resolveDshHome(),
        {
          category: body.category,
          priority: body.priority,
          target: body.target || hostProfile,
          title: body.title,
          detail: body.detail,
          suggestedAction: body.suggestedAction,
          requestedBy: body.requestedBy || 'companion-ui',
          allowDuplicate: body.allowDuplicate === true,
        },
        { ctx },
      )
    }),

    makePostRoute(ctx, '/contract/tickets/update', async (body) => {
      return updateEscalationTicket(resolveDshHome(), body.ticketId, {
        status: body.status,
        resolutionNote: body.resolutionNote,
      })
    }),
  ]
}

function buildToolDefinitions(ctx, activeProfile = detectActiveProfile({ ctx })) {
  const hostProfile = normalizeProfileTarget(activeProfile) || 'web'
  return [
    defineTool({
      name: 'dsh_guard_status',
      description:
        'Check the active DSH profile (Desktop or Web) in-process: checks package.json dependency drift, broken module links, '
        + 'cordis.patch.yml plugins/MCP/llm-pi-ai readiness, masked .credentials.yaml key readiness (never exposes secret values), '
        + 'startup context load summary, and local snapshot availability.',
      parameters: {
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Optional profile track override ("web" or "desktop"). Defaults to the active runtime track.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            healthy: { type: 'boolean', required: true },
            issuesCount: { type: 'integer', required: true },
            issues: { type: 'array', required: true, items: { type: 'string' } },
            summary: { type: 'string', required: true },
            releaseUrl: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const t = normalizeProfileTarget(args.target) || hostProfile
        const report = inspectHealth({ activeProfile: t, ctx })
        return {
          healthy: report.healthy,
          issuesCount: report.issuesCount,
          issues: report.issues,
          summary: formatHealthText(report),
          releaseUrl: RELEASE_URL,
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_context_audit',
      description:
        'Read-only L0 audit of startup context footprint for the active DSH profile: counts active MCP servers, '
        + 'model-visible Skills (~/.dsh/skills, ~/.agents/skills, plugin skills), and permanent prompt file sizes.',
      parameters: {
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Optional profile override ("web" or "desktop"). Defaults to the active runtime track.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            level: { type: 'string', required: true },
            estimatedBaseTokens: { type: 'integer', required: true },
            recommendations: { type: 'array', required: true, items: { type: 'string' } },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const dshHome = resolveDshHome()
        const t = normalizeProfileTarget(args.target) || hostProfile
        const health = inspectHealth({ dshHome, activeProfile: t, ctx })
        const audit = inspectContextAudit(dshHome, health, t)
        const p = audit.profile || audit.profiles[0] || { level: 'light', estimatedBaseTokens: 0 }
        return {
          level: p.level,
          estimatedBaseTokens: p.estimatedBaseTokens,
          recommendations: audit.recommendations,
          summary: formatContextAuditText(audit),
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_mcp_probe',
      description:
        'Read-only L0 probe for configured MCP servers on the active DSH profile: checks loopback TCP reachability '
        + '(localhost/127.0.0.1/::1 only, SSRF-safe) for HTTP/SSE servers and verifies executable/script paths on disk for stdio servers.',
      parameters: {
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Optional profile override ("web" or "desktop"). Defaults to the active runtime track.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            total: { type: 'integer', required: true },
            activeCount: { type: 'integer', required: true },
            unhealthyCount: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const dshHome = resolveDshHome()
        const t = normalizeProfileTarget(args.target) || hostProfile
        const health = inspectHealth({ dshHome, activeProfile: t, ctx })
        const probe = await probeMcpServers(dshHome, health.extensions, t)
        return {
          total: probe.total,
          activeCount: probe.activeCount,
          unhealthyCount: probe.unhealthyCount,
          summary: formatMcpProbeText(probe),
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_snapshots',
      description:
        'List local DSH configuration snapshots for the active profile track with live diff and pin status.',
      parameters: {
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Optional profile filter ("web" or "desktop"). Defaults to the active runtime track.',
        },
        limit: {
          type: 'integer',
          description: 'Maximum snapshots to return (1-50, default: 20).',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            guardInstalled: { type: 'boolean', required: true },
            total: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
            releaseUrl: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const t = normalizeProfileTarget(args.target) || hostProfile
        const report = inspectSnapshots({ target: t, limit: args.limit })
        return {
          guardInstalled: report.guardInstalled,
          total: report.total,
          summary: formatSnapshotsText(report),
          releaseUrl: report.releaseUrl,
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_backup',
      description:
        'Create a safe configuration snapshot (cordis.patch.yml, cordis.yml, package.json, settings.yaml; never copies .credentials.yaml) directly inside the companion plugin.',
      parameters: {
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Which standard profile config files to back up ("web" or "desktop"). Defaults to active runtime track.',
        },
        reason: {
          type: 'string',
          description: 'Short label for this manual backup snapshot.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            snapshotId: { type: 'string', required: true },
            itemCount: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const rawTarget = typeof args.target === 'string' ? args.target.trim() : ''
        const target = rawTarget ? normalizeProfileTarget(rawTarget) : hostProfile
        if (!target) {
          return { ok: false, snapshotId: '', itemCount: 0, summary: '仅支持 web 或 desktop 标准档案，无法创建快照。' }
        }
        const res = createSnapshot(resolveDshHome(), target, 'manual', args.reason || 'Agent 手动配置备份')
        return {
          ok: Boolean(res.ok),
          snapshotId: res.snapshot.id,
          itemCount: res.snapshot.itemCount,
          summary: `已生成配置快照 ${res.snapshot.id}（${res.snapshot.target} · ${res.snapshot.itemCount} 个配置文件，已自动排除 .credentials.yaml）。`,
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_open',
      description:
        'Locate or launch the optional Windows out-of-band DSHGuard desktop supervisor when process isolation, Windows DPAPI vault, or running-bundle rollback is needed.',
      parameters: {
        launch: {
          type: 'boolean',
          description: 'Set true to spawn DSHGuard.exe on Windows if installed (default: false).',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            installed: { type: 'boolean', required: true },
            launched: { type: 'boolean', required: true },
            message: { type: 'string', required: true },
            releaseUrl: { type: 'string', required: true },
            installerUrl: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{
          type: 'text',
          text: value.message + (value.installed ? '' : `\n安装包：${value.installerUrl}\n发布页：${value.releaseUrl}`),
        }],
      },
      async execute(args = {}) {
        const res = openGuard({ launch: Boolean(args.launch) })
        return {
          installed: res.installed,
          launched: res.launched,
          message: res.message,
          releaseUrl: res.releaseUrl,
          installerUrl: res.installerUrl || INSTALLER_URL,
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_scenes',
      description:
        'List, dry-run preview, apply, save, or delete work scene loadouts (lean-coding, creative-full, safe-mode, or custom scenes) '
        + 'for the target DSH profile while protecting @deepseek-ai/* core and self.',
      parameters: {
        action: {
          type: 'string',
          enum: ['list', 'preview', 'apply', 'save', 'delete'],
          description: 'Action to execute (default: list).',
        },
        sceneId: {
          type: 'string',
          description: 'Target scene ID (e.g. lean-coding, creative-full, safe-mode, or custom ID).',
        },
        name: {
          type: 'string',
          description: 'Optional display name when saving a custom scene.',
        },
        description: {
          type: 'string',
          description: 'Optional description when saving a custom scene.',
        },
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Optional profile track override ("web" or "desktop"). Defaults to active runtime track.',
        },
        dryRun: {
          type: 'boolean',
          description: 'When action="apply", set true to preview changes without modifying disk.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            action: { type: 'string', required: true },
            target: { type: 'string', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const dshHome = resolveDshHome()
        const t = normalizeProfileTarget(args.target) || hostProfile
        const act = String(args.action || 'list').trim().toLowerCase()
        const guard = locateGuardInstallation()
        if (act === 'preview') {
          const res = previewSceneApply(dshHome, args.sceneId, { target: t, guard, ctx })
          if (!res.ok) return { ok: false, action: act, target: t, summary: res.error || '预览失败' }
          return {
            ok: true,
            action: act,
            target: t,
            summary: `场景「${res.scene.name}」Dry-Run (${t}): 插件变更 ${res.pluginChanges.length}，MCP变更 ${res.mcpChanges.length}，技能变更 ${res.skillChanges.length}`,
          }
        }
        if (act === 'apply') {
          const res = applyScene(dshHome, args.sceneId, { target: t, dryRun: Boolean(args.dryRun), guard, ctx })
          if (!res.ok) return { ok: false, action: act, target: t, summary: res.error || '应用场景失败' }
          return {
            ok: true,
            action: act,
            target: t,
            summary: res.restartHint || `已应用 ${args.sceneId}`,
          }
        }
        if (act === 'save') {
          const res = saveCustomScene(
            dshHome,
            { id: args.sceneId, name: args.name, description: args.description, captureCurrent: true },
            { target: t, guard, ctx },
          )
          return {
            ok: Boolean(res.ok),
            action: act,
            target: t,
            summary: res.ok ? `已保存自定义场景 ${res.scene.name} (${res.scene.id})` : (res.error || '保存失败'),
          }
        }
        if (act === 'delete') {
          const res = deleteCustomScene(dshHome, args.sceneId)
          return {
            ok: Boolean(res.ok),
            action: act,
            target: t,
            summary: res.ok ? `已删除自定义场景 ${res.deletedId}` : (res.error || '删除失败'),
          }
        }
        const list = listScenes(dshHome, { target: t, guard, ctx })
        return { ok: Boolean(list.ok), action: 'list', target: t, summary: formatScenesText(list) }
      },
    }),

    defineTool({
      name: 'dsh_guard_profile_diff',
      description:
        'On-demand explicit comparison between "web" and "desktop" profiles for llm-providers, mcp-servers, and permissions sections.',
      parameters: {
        source: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Source profile ("web" or "desktop"). Defaults to active track.',
        },
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Target profile to compare against. Defaults to the opposite track.',
        },
        sections: {
          type: 'array',
          items: { type: 'string' },
          description: 'Optional filter sections from llm-providers, mcp-servers, permissions.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            inSync: { type: 'boolean', required: true },
            totalDiffs: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const res = inspectProfileDiff(resolveDshHome(), {
          source: args.source || hostProfile,
          target: args.target,
          sections: Array.isArray(args.sections) ? args.sections : undefined,
          ctx,
        })
        if (!res.ok) return { inSync: false, totalDiffs: 0, summary: res.error || '双端比对失败' }
        return {
          inSync: Boolean(res.inSync),
          totalDiffs: Number(res.totalDiffs) || 0,
          summary: formatProfileDiffText(res),
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_storage_audit',
      description:
        'Audit ~/.dsh storage footprint by bucket (cache, profile backups, attachments, sessions, snapshots), '
        + 'run safe dry-run recycle planning, move non-credential items to guard-recycle, or restore a recycle batch.',
      parameters: {
        action: {
          type: 'string',
          enum: ['inspect', 'dry-run', 'recycle', 'restore'],
          description: 'Operation mode (default: inspect).',
        },
        buckets: {
          type: 'array',
          items: { type: 'string' },
          description: 'Target buckets for dry-run/recycle (defaults to cache and profile-bak; credential backups are always skipped).',
        },
        minAgeDays: {
          type: 'integer',
          description: 'Optional minimum age in days before items qualify for cleanup.',
        },
        batchId: {
          type: 'string',
          description: 'Recycle batch ID when action="restore".',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            totalBytes: { type: 'integer', required: true },
            reclaimableBytes: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const dshHome = resolveDshHome()
        const act = String(args.action || 'inspect').trim().toLowerCase()
        if (act === 'dry-run' || act === 'recycle') {
          const res = executeStorageCleanup(dshHome, {
            buckets: Array.isArray(args.buckets) ? args.buckets : undefined,
            minAgeDays: args.minAgeDays,
            dryRun: act === 'dry-run',
          })
          return {
            ok: Boolean(res.ok),
            totalBytes: Number(res.movedBytes ?? res.totalBytes ?? 0),
            reclaimableBytes: Number(res.movedBytes ?? res.totalBytes ?? 0),
            summary: res.ok
              ? (act === 'dry-run'
                  ? `Dry-Run 预计回收 ${res.itemCount} 文件 (${res.humanTotalSize})，已跳过敏感备份 ${res.skippedSensitiveCount} 项`
                  : res.message)
              : (res.error || '存储清理失败'),
          }
        }
        if (act === 'restore') {
          const res = restoreRecycleBatch(dshHome, args.batchId)
          return {
            ok: Boolean(res.ok),
            totalBytes: Number(res.restoredBytes || 0),
            reclaimableBytes: 0,
            summary: res.ok ? res.message : (res.error || '还原失败'),
          }
        }
        const report = inspectStorageHygiene(dshHome)
        return {
          ok: Boolean(report.ok),
          totalBytes: report.totalBytes,
          reclaimableBytes: report.reclaimableBytes,
          summary: formatStorageHygieneText(report),
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_log_radar',
      description:
        'Bounded low-token log diagnostic radar scanning recent ~/.dsh/logs and desktop host logs with strict secret & home path redaction.',
      parameters: {
        hours: {
          type: 'integer',
          description: 'Lookback time window in hours (1-720, default: 168).',
        },
        maxGroups: {
          type: 'integer',
          description: 'Maximum deduplicated error/warn signatures to return (1-100, default: 25).',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            errorCount: { type: 'integer', required: true },
            warnCount: { type: 'integer', required: true },
            uniqueCount: { type: 'integer', required: true },
            scannedFiles: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const report = inspectLogRadar(resolveDshHome(), {
          hours: args.hours,
          maxGroups: args.maxGroups,
        })
        return {
          errorCount: report.errorCount,
          warnCount: report.warnCount,
          uniqueCount: report.uniqueCount,
          scannedFiles: report.scannedFiles,
          summary: formatLogRadarText(report),
        }
      },
    }),
    defineTool({
      name: 'dsh_guard_model_routing',
      description:
        'Keyless LLM routing health matrix & lossless tuning for llm-pi-ai: inspect protocol/baseURL health & orphan credential keys, '
        + 'toggle an individual model via reversible in-place comments, or tune provider reasoning & cacheRetention (auto-snapshot before L2 writes).',
      parameters: {
        action: {
          type: 'string',
          enum: ['inspect', 'toggle-model', 'tune'],
          description: 'Operation mode (default: inspect).',
        },
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Target profile ("web" or "desktop"). Defaults to active track.',
        },
        providerId: {
          type: 'string',
          description: 'Provider route ID when action="toggle-model" or "tune".',
        },
        modelId: {
          type: 'string',
          description: 'Model ID when action="toggle-model".',
        },
        disabled: {
          type: 'boolean',
          description: 'Set true to disable or false to enable when action="toggle-model".',
        },
        reasoning: {
          type: 'string',
          description: 'Reasoning level (off|minimal|low|medium|high|xhigh|max|default) when action="tune".',
        },
        cacheRetention: {
          type: 'string',
          description: 'Prompt cache retention (none|short|long|default) when action="tune".',
        },
        dryRun: {
          type: 'boolean',
          description: 'When true, preview changes without writing disk.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            providerCount: { type: 'integer', required: true },
            activeModels: { type: 'integer', required: true },
            orphanCredentialCount: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const dshHome = resolveDshHome()
        const t = normalizeProfileTarget(args.target) || hostProfile
        const act = String(args.action || 'inspect').trim().toLowerCase()
        if (act === 'toggle-model') {
          const res = toggleModelEntry(dshHome, {
            target: t,
            providerId: args.providerId,
            modelId: args.modelId,
            disabled: Boolean(args.disabled),
            dryRun: args.dryRun === true,
            ctx,
          })
          const matrix = inspectModelRouting(dshHome, { target: t, ctx })
          return {
            ok: Boolean(res.ok),
            providerCount: matrix.summary.providerCount,
            activeModels: matrix.summary.activeModels,
            orphanCredentialCount: matrix.summary.orphanCredentialCount,
            summary: res.ok ? (res.restartHint || res.message) : (res.error || '切换模型失败'),
          }
        }
        if (act === 'tune') {
          const res = tuneProviderRouting(dshHome, {
            target: t,
            providerId: args.providerId,
            reasoning: args.reasoning,
            cacheRetention: args.cacheRetention,
            dryRun: args.dryRun === true,
            ctx,
          })
          const matrix = inspectModelRouting(dshHome, { target: t, ctx })
          return {
            ok: Boolean(res.ok),
            providerCount: matrix.summary.providerCount,
            activeModels: matrix.summary.activeModels,
            orphanCredentialCount: matrix.summary.orphanCredentialCount,
            summary: res.ok ? (res.restartHint || res.message) : (res.error || '路由微调失败'),
          }
        }
        const report = inspectModelRouting(dshHome, { target: t, ctx })
        return {
          ok: Boolean(report.ok),
          providerCount: report.summary.providerCount,
          activeModels: report.summary.activeModels,
          orphanCredentialCount: report.summary.orphanCredentialCount,
          summary: formatRoutingText(report),
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_security_baseline',
      description:
        'Read-only L0 security baseline audit of DSH profiles: checks permission presets (sandbox & approval), developer flags, '
        + 'network/bridge exposure, and credential file posture without reading secret values.',
      parameters: {
        target: {
          type: 'string',
          enum: ['web', 'desktop', 'all'],
          description: 'Profile scope ("web", "desktop", or "all"). Defaults to active runtime track.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            posture: { type: 'string', required: true },
            highCount: { type: 'integer', required: true },
            warnCount: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const raw = String(args.target || '').trim().toLowerCase()
        const t = raw === 'all' ? 'all' : normalizeProfileTarget(raw) || hostProfile
        const report = inspectSecurityBaseline(resolveDshHome(), { target: t, ctx })
        return {
          ok: Boolean(report.ok),
          posture: report.posture,
          highCount: report.counts.high,
          warnCount: report.counts.warn,
          summary: formatBaselineText(report),
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_blueprint',
      description:
        'Export a zero-secret sanitized environment blueprint (providers, MCP templates, permissions, skills, deps) '
        + 'or run guided dry-run preview / transactional import into a DSH profile.',
      parameters: {
        action: {
          type: 'string',
          enum: ['export', 'preview', 'import'],
          description: 'Blueprint action (default: export).',
        },
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Target profile ("web" or "desktop"). Defaults to active track.',
        },
        saveToFile: {
          type: 'boolean',
          description: 'When action="export", optionally persist blueprint JSON under ~/.dsh/guard-state/blueprints.',
        },
        blueprintJson: {
          type: 'string',
          description: 'Sanitized blueprint JSON string required when action="preview" or "import".',
        },
        sections: {
          type: 'array',
          items: { type: 'string' },
          description: 'Optional section filter from providers, mcp-servers, permissions, skills.',
        },
        overwrite: {
          type: 'boolean',
          description: 'Whether to overwrite existing matching entries during preview/import.',
        },
        dryRun: {
          type: 'boolean',
          description: 'When action="import", preview changes without writing disk.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            action: { type: 'string', required: true },
            totalChanges: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const dshHome = resolveDshHome()
        const t = normalizeProfileTarget(args.target) || hostProfile
        const act = String(args.action || 'export').trim().toLowerCase()
        if (act === 'preview' || act === 'import') {
          let parsed
          try {
            parsed = JSON.parse(String(args.blueprintJson || ''))
          } catch {
            return { ok: false, action: act, totalChanges: 0, summary: 'blueprintJson 不是合法的 JSON 字符串' }
          }
          const sections = Array.isArray(args.sections)
            ? args.sections.filter((s) => BLUEPRINT_SECTIONS.includes(s))
            : undefined
          const res =
            act === 'preview'
              ? planBlueprintImport(dshHome, parsed, { target: t, sections, overwrite: args.overwrite === true, ctx })
              : applyBlueprintImport(dshHome, parsed, {
                  target: t,
                  sections,
                  overwrite: args.overwrite === true,
                  dryRun: args.dryRun === true,
                  ctx,
                })
          return {
            ok: Boolean(res.ok),
            action: act,
            totalChanges: Number(res.totalChanges || 0),
            summary: res.ok ? (res.restartHint || formatBlueprintPlanText(res)) : (res.error || '蓝图操作失败'),
          }
        }
        const res = exportSanitizedBlueprint(dshHome, {
          target: t,
          saveToFile: args.saveToFile === true,
          ctx,
        })
        return {
          ok: Boolean(res.ok),
          action: 'export',
          totalChanges: 0,
          summary: res.ok ? JSON.stringify(res.blueprint, null, 2) : (res.error || '导出蓝图失败'),
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_health_summary',
      description:
        'L0 standardized governance projection: builds or reads the redacted ~/.dsh/guard-state/health-summary.json '
        + '(zero secrets, zero absolute local paths) summarizing runtime health, context footprint, routing, baseline, pending plans & open tickets.',
      parameters: {
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Target profile ("web" or "desktop"). Defaults to active track.',
        },
        write: {
          type: 'boolean',
          description: 'When true (default), refreshes and atomically writes guard-state/health-summary.json; when false, builds read-only without disk write.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            relPath: { type: 'string', required: true },
            healthy: { type: 'boolean', required: true },
            pendingPlans: { type: 'integer', required: true },
            openTickets: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const dshHome = resolveDshHome()
        const t = normalizeProfileTarget(args.target) || hostProfile
        const shouldWrite = args.write !== false
        if (shouldWrite) {
          const res = writeHealthSummaryProjection(dshHome, { target: t, ctx })
          return {
            ok: Boolean(res.ok),
            relPath: res.relPath,
            healthy: Boolean(res.summary.healthy),
            pendingPlans: Number(res.summary.contract?.pendingPlans || 0),
            openTickets: Number(res.summary.contract?.openTickets || 0),
            summary: formatHealthSummaryText(res.summary),
          }
        }
        const summary = buildHealthSummaryProjection(dshHome, { target: t, ctx })
        return {
          ok: true,
          relPath: 'guard-state/health-summary.json',
          healthy: Boolean(summary.healthy),
          pendingPlans: Number(summary.contract?.pendingPlans || 0),
          openTickets: Number(summary.contract?.openTickets || 0),
          summary: formatHealthSummaryText(summary),
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_change_plan',
      description:
        'Standardized L1/L2 change plan & approval workflow: list plans, create a Dry-Run pending change plan '
        + '(scene-apply, toggle-entry, mcp-timeout, routing-toggle-model, routing-tune, snapshot-restore, storage-recycle, repair-links), '
        + 'approve & execute a pending plan with automatic rollback snapshot, or cancel a pending plan.',
      parameters: {
        action: {
          type: 'string',
          enum: ['list', 'create', 'approve', 'cancel'],
          description: 'Operation mode (default: list).',
        },
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Target profile ("web" or "desktop"). Defaults to active track.',
        },
        operation: {
          type: 'string',
          description: 'Operation type when action="create".',
        },
        planId: {
          type: 'string',
          description: 'Plan ID when action="approve" or "cancel".',
        },
        paramsJson: {
          type: 'string',
          description: 'Optional JSON object string of operation parameters when action="create".',
        },
        reason: {
          type: 'string',
          description: 'Optional human-readable reason when action="create" or "cancel".',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            action: { type: 'string', required: true },
            planId: { type: 'string', required: true },
            status: { type: 'string', required: true },
            rollbackSnapshotId: { type: 'string', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const dshHome = resolveDshHome()
        const t = normalizeProfileTarget(args.target) || hostProfile
        const act = String(args.action || 'list').trim().toLowerCase()
        if (act === 'create') {
          let params = {}
          if (args.paramsJson) {
            try {
              const parsed = JSON.parse(String(args.paramsJson))
              if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) params = parsed
            } catch {
              return { ok: false, action: 'create', planId: '', status: 'error', rollbackSnapshotId: '', summary: 'paramsJson 不是合法的 JSON 对象' }
            }
          }
          const res = createChangePlan(
            dshHome,
            { operation: args.operation, target: t, params, reason: args.reason, requestedBy: 'agent-tool' },
            { ctx },
          )
          return {
            ok: Boolean(res.ok),
            action: 'create',
            planId: res.plan?.planId || '',
            status: res.plan?.status || '',
            rollbackSnapshotId: '',
            summary: res.ok ? `已创建待审变更单 ${res.plan.planId}: ${res.plan.summary}` : (res.error || '创建变更单失败'),
          }
        }
        if (act === 'approve') {
          const res = approveAndExecuteChangePlan(dshHome, args.planId, { approvedBy: 'agent-tool', ctx })
          return {
            ok: Boolean(res.ok),
            action: 'approve',
            planId: res.plan?.planId || String(args.planId || ''),
            status: res.plan?.status || '',
            rollbackSnapshotId: res.rollbackSnapshotId || '',
            summary: res.ok ? `${res.message}${res.rollbackSnapshotId ? ` (回滚锚点: ${res.rollbackSnapshotId})` : ''}` : (res.error || '执行变更单失败'),
          }
        }
        if (act === 'cancel') {
          const res = cancelChangePlan(dshHome, args.planId, { cancelledBy: 'agent-tool', reason: args.reason })
          return {
            ok: Boolean(res.ok),
            action: 'cancel',
            planId: res.plan?.planId || String(args.planId || ''),
            status: res.plan?.status || '',
            rollbackSnapshotId: '',
            summary: res.ok ? `已取消变更单 ${res.plan.planId}` : (res.error || '取消变更单失败'),
          }
        }
        const report = listChangePlans(dshHome)
        return {
          ok: Boolean(report.ok),
          action: 'list',
          planId: '',
          status: `pending=${report.counts.pending}`,
          rollbackSnapshotId: '',
          summary: formatChangePlansText(report),
        }
      },
    }),

    defineTool({
      name: 'dsh_guard_escalation_ticket',
      description:
        'Out-of-band heavy-action escalation tickets (process-unlock, cold-package-op, vault-dpapi, runtime-upgrade, host-restart): '
        + 'suggest, list, create (redacted & deduplicated), or update ticket status for the user or native DSHGuard desktop app.',
      parameters: {
        action: {
          type: 'string',
          enum: ['list', 'suggest', 'create', 'update'],
          description: 'Operation mode (default: list).',
        },
        target: {
          type: 'string',
          enum: ['web', 'desktop'],
          description: 'Target profile ("web" or "desktop"). Defaults to active track.',
        },
        category: {
          type: 'string',
          description: 'Ticket category when action="create".',
        },
        priority: {
          type: 'string',
          enum: ['high', 'normal', 'low'],
          description: 'Priority when action="create".',
        },
        title: {
          type: 'string',
          description: 'Short ticket title when action="create".',
        },
        detail: {
          type: 'string',
          description: 'Redacted context detail when action="create".',
        },
        suggestedAction: {
          type: 'string',
          description: 'Recommended out-of-band remediation step when action="create".',
        },
        ticketId: {
          type: 'string',
          description: 'Ticket ID when action="update".',
        },
        status: {
          type: 'string',
          enum: ['open', 'acknowledged', 'resolved', 'dismissed'],
          description: 'New status when action="update".',
        },
        resolutionNote: {
          type: 'string',
          description: 'Optional resolution note when action="update".',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            action: { type: 'string', required: true },
            ticketId: { type: 'string', required: true },
            openCount: { type: 'integer', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const dshHome = resolveDshHome()
        const t = normalizeProfileTarget(args.target) || hostProfile
        const act = String(args.action || 'list').trim().toLowerCase()
        if (act === 'suggest') {
          const res = suggestEscalationTickets(dshHome, { target: t, ctx })
          const listed = listEscalationTickets(dshHome)
          const text =
            res.suggestions.length === 0
              ? '当前运行端暂无需要带外升级的建议工单。'
              : res.suggestions.map((s, idx) => `${idx + 1}. [${s.category}/${s.priority}] ${s.title}`).join('\n')
          return {
            ok: true,
            action: 'suggest',
            ticketId: '',
            openCount: (listed.counts.open || 0) + (listed.counts.acknowledged || 0),
            summary: text,
          }
        }
        if (act === 'create') {
          const res = createEscalationTicket(
            dshHome,
            {
              category: args.category,
              priority: args.priority,
              target: t,
              title: args.title,
              detail: args.detail,
              suggestedAction: args.suggestedAction,
              requestedBy: 'agent-tool',
            },
            { ctx },
          )
          const listed = listEscalationTickets(dshHome)
          return {
            ok: Boolean(res.ok),
            action: 'create',
            ticketId: res.ticket?.ticketId || '',
            openCount: (listed.counts.open || 0) + (listed.counts.acknowledged || 0),
            summary: res.ok
              ? `${res.deduplicated ? '已复用未结工单' : '已新建带外工单'} ${res.ticket.ticketId}: ${res.ticket.title}`
              : (res.error || '新建工单失败'),
          }
        }
        if (act === 'update') {
          const res = updateEscalationTicket(dshHome, args.ticketId, {
            status: args.status,
            resolutionNote: args.resolutionNote,
          })
          const listed = listEscalationTickets(dshHome)
          return {
            ok: Boolean(res.ok),
            action: 'update',
            ticketId: res.ticket?.ticketId || String(args.ticketId || ''),
            openCount: (listed.counts.open || 0) + (listed.counts.acknowledged || 0),
            summary: res.ok ? `已更新工单 ${res.ticket.ticketId} -> ${res.ticket.status}` : (res.error || '更新工单失败'),
          }
        }
        const report = listEscalationTickets(dshHome)
        return {
          ok: Boolean(report.ok),
          action: 'list',
          ticketId: '',
          openCount: (report.counts.open || 0) + (report.counts.acknowledged || 0),
          summary: formatTicketsText(report),
        }
      },
    }),
  ]
}

export function apply(ctx) {
  let activeProfile = 'web'
  try {
    activeProfile = detectActiveProfile({ ctx })
  } catch {
    activeProfile = detectActiveProfile()
  }

  ctx.inject(['tools'], (toolsCtx) => {
    const definitions = buildToolDefinitions(ctx, activeProfile)
    const disposers = definitions.map((def) => toolsCtx.tools.register(def))
    toolsCtx.effect(() => () => {
      for (const dispose of disposers) {
        if (typeof dispose === 'function') dispose()
      }
    })
  })

  ctx.inject(['commands'], (cmdCtx) => {
    const dispose = cmdCtx.commands.register({
      name: 'guard',
      description: 'DSH 守护伴生命令：/guard [status|context|mcp|scenes|diff|storage|logs|routing|baseline|blueprint|summary|plans|tickets|snapshots|backup|open]',
      input: { hint: '[status|context|mcp|scenes|diff|storage|logs|routing|baseline|blueprint|summary|plans|tickets|snapshots|backup|open]' },
      async handler(invocation) {
        const raw = String((invocation && invocation.rawInput) || '').trim()
        const parts = raw ? raw.split(/\s+/) : []
        const sub = (parts[0] || '').toLowerCase()
        if (sub === 'context' || sub === 'ctx') {
          const dshHome = resolveDshHome()
          const target = normalizeProfileTarget(parts[1]) || activeProfile
          const health = inspectHealth({ dshHome, activeProfile: target, ctx })
          return { kind: 'success', text: formatContextAuditText(inspectContextAudit(dshHome, health, target)) }
        }
        if (sub === 'mcp' || sub === 'probe') {
          const dshHome = resolveDshHome()
          const target = normalizeProfileTarget(parts[1]) || activeProfile
          const health = inspectHealth({ dshHome, activeProfile: target, ctx })
          const probe = await probeMcpServers(dshHome, health.extensions, target)
          return { kind: 'success', text: formatMcpProbeText(probe) }
        }
        if (sub === 'scenes' || sub === 'scene') {
          const dshHome = resolveDshHome()
          const act = (parts[1] || '').toLowerCase()
          if (act === 'apply' && parts[2]) {
            const res = applyScene(dshHome, parts[2], { target: normalizeProfileTarget(parts[3]) || activeProfile, ctx })
            return { kind: res.ok ? 'success' : 'error', text: res.ok ? (res.restartHint || `已应用 ${parts[2]}`) : res.error }
          }
          if (act === 'preview' && parts[2]) {
            const res = previewSceneApply(dshHome, parts[2], { target: normalizeProfileTarget(parts[3]) || activeProfile, ctx })
            return {
              kind: res.ok ? 'success' : 'error',
              text: res.ok
                ? `场景「${res.scene.name}」Dry-Run (${res.target}): 插件 ${res.pluginChanges.length}，MCP ${res.mcpChanges.length}，技能 ${res.skillChanges.length}`
                : res.error,
            }
          }
          const target = normalizeProfileTarget(parts[1]) || activeProfile
          return { kind: 'success', text: formatScenesText(listScenes(dshHome, { target, ctx })) }
        }
        if (sub === 'diff') {
          const src = normalizeProfileTarget(parts[1]) || activeProfile
          const dst = normalizeProfileTarget(parts[2]) || (src === 'desktop' ? 'web' : 'desktop')
          return { kind: 'success', text: formatProfileDiffText(inspectProfileDiff(resolveDshHome(), { source: src, target: dst, ctx })) }
        }
        if (sub === 'storage' || sub === 'disk') {
          return { kind: 'success', text: formatStorageHygieneText(inspectStorageHygiene(resolveDshHome())) }
        }
        if (sub === 'logs' || sub === 'radar') {
          const hours = parts[1] && Number.isFinite(Number(parts[1])) ? Number(parts[1]) : 168
          return { kind: 'success', text: formatLogRadarText(inspectLogRadar(resolveDshHome(), { hours })) }
        }
        if (sub === 'routing' || sub === 'models') {
          const target = normalizeProfileTarget(parts[1]) || activeProfile
          return { kind: 'success', text: formatRoutingText(inspectModelRouting(resolveDshHome(), { target, ctx })) }
        }
        if (sub === 'baseline' || sub === 'sec' || sub === 'security') {
          const rawT = (parts[1] || '').toLowerCase()
          const target = rawT === 'all' ? 'all' : normalizeProfileTarget(rawT) || activeProfile
          return { kind: 'success', text: formatBaselineText(inspectSecurityBaseline(resolveDshHome(), { target, ctx })) }
        }
        if (sub === 'blueprint' || sub === 'bp') {
          const saveMode = (parts[1] || '').toLowerCase() === 'save'
          const target = normalizeProfileTarget(saveMode ? parts[2] : parts[1]) || activeProfile
          const res = exportSanitizedBlueprint(resolveDshHome(), { target, saveToFile: saveMode, ctx })
          if (!res.ok) return { kind: 'error', text: res.error || '蓝图导出失败' }
          return {
            kind: 'success',
            text: saveMode
              ? `已导出脱敏蓝图 (${target}): ${res.blueprint.providers.length} 提供商 · ${res.blueprint.mcpServers.length} MCP · SHA256=${res.blueprint.integritySha256.slice(0, 12)}`
              : `脱敏蓝图摘要 (${target}): 提供商 ${res.blueprint.providers.length} · MCP ${res.blueprint.mcpServers.length} · 技能 ${res.blueprint.skills.length} · 所需凭据键 ${res.blueprint.requiredEnvKeys.length}`,
          }
        }
        if (sub === 'summary') {
          const target = normalizeProfileTarget(parts[1]) || activeProfile
          const proj = writeHealthSummaryProjection(resolveDshHome(), { target, ctx })
          return { kind: 'success', text: formatHealthSummaryText(proj.summary) }
        }
        if (sub === 'plans' || sub === 'plan') {
          const act = (parts[1] || 'list').toLowerCase()
          const dshHome = resolveDshHome()
          if (act === 'approve' && parts[2]) {
            const res = approveAndExecuteChangePlan(dshHome, parts[2], { approvedBy: 'slash-guard', ctx })
            return { kind: res.ok ? 'success' : 'error', text: res.ok ? res.message : res.error }
          }
          if (act === 'cancel' && parts[2]) {
            const res = cancelChangePlan(dshHome, parts[2], { cancelledBy: 'slash-guard' })
            return { kind: res.ok ? 'success' : 'error', text: res.ok ? `已取消变更单 ${parts[2]}` : res.error }
          }
          return { kind: 'success', text: formatChangePlansText(listChangePlans(dshHome)) }
        }
        if (sub === 'tickets' || sub === 'ticket') {
          const dshHome = resolveDshHome()
          if ((parts[1] || '').toLowerCase() === 'suggest') {
            const sugg = suggestEscalationTickets(dshHome, { target: activeProfile, ctx })
            const txt =
              sugg.suggestions.length === 0
                ? '当前运行端暂无带外工单建议'
                : sugg.suggestions.map((s, i) => `${i + 1}. [${s.category}/${s.priority}] ${s.title}`).join('\n')
            return { kind: 'success', text: txt }
          }
          return { kind: 'success', text: formatTicketsText(listEscalationTickets(dshHome)) }
        }
        if (sub === 'snapshots' || sub === 'snap') {
          return { kind: 'success', text: formatSnapshotsText(inspectSnapshots({ target: activeProfile })) }
        }
        if (sub === 'backup') {
          const t = normalizeProfileTarget(parts[1]) || activeProfile
          const res = createSnapshot(resolveDshHome(), t, 'manual', '命令 /guard backup 创建')
          return {
            kind: 'success',
            text: `已创建配置快照 ${res.snapshot.id}（${res.snapshot.target} · ${res.snapshot.itemCount} 个文件，已自动跳过 .credentials.yaml）`,
          }
        }
        if (sub === 'open') {
          const res = openGuard({ launch: true })
          return {
            kind: 'success',
            text: res.message + (res.installed ? '' : `\n安装包：${res.installerUrl || INSTALLER_URL}\n发布页：${res.releaseUrl}`),
          }
        }
        return { kind: 'success', text: formatHealthText(inspectHealth({ activeProfile, ctx })) }
      },
    })
    if (typeof cmdCtx.effect === 'function' && typeof dispose === 'function') {
      cmdCtx.effect(() => dispose, 'dsh-guard: command /guard')
    }
  })

  ctx.inject(['webServer'], (webCtx) => {
    if (!webCtx || !webCtx.webServer || typeof webCtx.webServer.register !== 'function') return
    for (const route of buildRouteTable(ctx, activeProfile)) {
      if (typeof webCtx.effect === 'function') {
        webCtx.effect(() => webCtx.webServer.register(route), `dsh-guard: route ${route.path}`)
      } else {
        webCtx.webServer.register(route)
      }
    }
  })
}

export {
  apply as default,
  name,
  BLUEPRINT_KIND,
  BLUEPRINT_SCHEMA_VERSION,
  BLUEPRINT_SECTIONS,
  BUILTIN_SCENES,
  CACHE_RETENTION_VALUES,
  CHANGE_PLAN_KIND,
  CHANGE_PLAN_OPERATIONS,
  CONTRACT_SCHEMA_VERSION,
  DISABLED_MODEL_TAG,
  ESCALATION_TICKET_KIND,
  HEALTH_SUMMARY_KIND,
  SUPPORTED_PROTOCOLS,
  SYNC_SECTIONS,
  THINKING_LEVELS,
  TICKET_CATEGORIES,
  TICKET_PRIORITIES,
  TICKET_STATUSES,
  applyBlueprintImport,
  applyScene,
  createSnapshot,
  deleteCustomScene,
  detectActiveProfile,
  discoverProfiles,
  executeStorageCleanup,
  exportSanitizedBlueprint,
  formatBaselineText,
  formatBlueprintPlanText,
  formatContextAuditText,
  formatHealthText,
  formatLogRadarText,
  formatMcpProbeText,
  formatProfileDiffText,
  formatRoutingText,
  formatScenesText,
  formatSnapshotsText,
  formatStorageHygieneText,
  inspectContextAudit,
  inspectHealth,
  inspectLogRadar,
  inspectModelRouting,
  inspectProfileDiff,
  inspectSecurityBaseline,
  inspectSkills,
  inspectSnapshots,
  inspectStorageHygiene,
  listRecycleBatches,
  listScenes,
  loadCustomScenes,
  locateGuardInstallation,
  normalizeProfileTarget,
  openGuard,
  parsePiAiRoutingDoc,
  pinSnapshot,
  planBlueprintImport,
  planStorageCleanup,
  previewSceneApply,
  probeMcpServers,
  readAuditLog,
  redactLogLine,
  repairBrokenModuleLinks,
  restoreRecycleBatch,
  restoreSnapshotConfig,
  sanitizeUrlForDisplay,
  saveCustomScene,
  syncProfileSections,
  toggleModelEntry,
  togglePatchEntry,
  toggleSkillVisibility,
  tuneProviderRouting,
  updateMcpTimeout,
  upsertCredentialKey,
  validateBlueprint,
  validateProfileName,
  approveAndExecuteChangePlan,
  buildHealthSummaryProjection,
  cancelChangePlan,
  createChangePlan,
  createEscalationTicket,
  formatChangePlansText,
  formatHealthSummaryText,
  formatTicketsText,
  listChangePlans,
  listEscalationTickets,
  readHealthSummaryProjection,
  suggestEscalationTickets,
  updateEscalationTicket,
  writeHealthSummaryProjection,
}
