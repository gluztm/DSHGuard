import { BLUEPRINT_SECTIONS, SYNC_SECTIONS, applyBlueprintImport, approveAndExecuteChangePlan, cancelChangePlan, createChangePlan, createEscalationTicket, executeStorageCleanup, exportSanitizedBlueprint, inspectLogRadar, inspectModelRouting, inspectProfileDiff, inspectSecurityBaseline, inspectStorageHygiene, listChangePlans, listEscalationTickets, normalizeProfileTarget, normalizeUsageRange, planBlueprintImport, readHealthSummaryProjection, resolveDshHome, restoreRecycleBatch, suggestEscalationTickets, syncProfileSections, toggleModelEntry, tuneProviderRouting, updateEscalationTicket, writeHealthSummaryProjection } from '../inspector.mjs'
import { createGuardPublicService } from '../chief-bridge.mjs'
import { makeGetRoute, makePostRoute, resolveRouteTarget } from './helpers.mjs'

export function buildGovernanceRoutes(ctx, hostProfile, guardService = null) {
  return [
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
      const res = syncProfileSections(resolveDshHome(), {
        source,
        target,
        sections,
        keys,
        dryRun: body.dryRun === true,
        ctx,
      })
      if (res && res.ok !== false && body.dryRun !== true) guardService?.invalidate('profile.sync')
      return res
    }),

    makeGetRoute(ctx, '/storage', async () => {
      return inspectStorageHygiene(resolveDshHome())
    }),

    makePostRoute(ctx, '/storage/recycle', async (body) => {
      const buckets = Array.isArray(body.buckets)
        ? body.buckets.map((b) => String(b || '').trim()).filter(Boolean)
        : undefined
      const minAgeDays = body.minAgeDays !== undefined ? Number(body.minAgeDays) : 0
      const res = executeStorageCleanup(resolveDshHome(), {
        buckets,
        minAgeDays,
        dryRun: body.dryRun === true,
      })
      if (res && res.ok !== false && body.dryRun !== true) guardService?.invalidate('storage.recycle')
      return res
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
      const res = toggleModelEntry(resolveDshHome(), {
        target,
        providerId: typeof body.providerId === 'string' ? body.providerId : '',
        modelId: typeof body.modelId === 'string' ? body.modelId : '',
        disabled: Boolean(body.disabled),
        dryRun: body.dryRun === true,
        ctx,
      })
      if (res && res.ok !== false && body.dryRun !== true) guardService?.invalidate('routing.toggle')
      return res
    }),

    makePostRoute(ctx, '/routing/tune', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const res = tuneProviderRouting(resolveDshHome(), {
        target,
        providerId: typeof body.providerId === 'string' ? body.providerId : '',
        reasoning: body.reasoning,
        cacheRetention: body.cacheRetention,
        dryRun: body.dryRun === true,
        ctx,
      })
      if (res && res.ok !== false && body.dryRun !== true) guardService?.invalidate('routing.tune')
      return res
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
        const res = applyBlueprintImport(resolveDshHome(), body.blueprint, {
          target,
          sections,
          overwrite: body.overwrite === true,
          dryRun: body.dryRun === true,
          ctx,
        })
        if (res && res.ok !== false && body.dryRun !== true) guardService?.invalidate('blueprint.import')
        return res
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

    makeGetRoute(ctx, '/contract/bridge', async (searchParams) => {
      const target = resolveRouteTarget(searchParams.get('target'), hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const usageRange = normalizeUsageRange(searchParams.get('range') || '24h')
      const force = searchParams.get('refresh') === '1' || searchParams.get('refresh') === 'true'
      const svc = guardService || createGuardPublicService({ ctx, activeProfile: hostProfile })
      return {
        ok: true,
        bridge: svc.getBridgeStatus(),
        snapshot: svc.getSnapshot({ target, usageRange, force }),
      }
    }),

    makePostRoute(ctx, '/contract/plans/create', async (body) => {
      const target = resolveRouteTarget(body.target, hostProfile)
      if (!target) return { ok: false, error: '仅支持 web 或 desktop 档案' }
      const res = createChangePlan(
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
      if (res && res.ok !== false) guardService?.invalidate('plan.create')
      return res
    }),

    makePostRoute(ctx, '/contract/plans/approve', async (body) => {
      const res = approveAndExecuteChangePlan(resolveDshHome(), body.planId, {
        approvedBy: body.approvedBy || 'user',
        ctx,
      })
      if (res && res.ok !== false) guardService?.invalidate('plan.approve')
      return res
    }),

    makePostRoute(ctx, '/contract/plans/cancel', async (body) => {
      const res = cancelChangePlan(resolveDshHome(), body.planId, {
        cancelledBy: body.cancelledBy || 'user',
        reason: body.reason,
      })
      if (res && res.ok !== false) guardService?.invalidate('plan.cancel')
      return res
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
      const res = createEscalationTicket(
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
      if (res && res.ok !== false) guardService?.invalidate('ticket.create')
      return res
    }),

    makePostRoute(ctx, '/contract/tickets/update', async (body) => {
      const res = updateEscalationTicket(resolveDshHome(), body.ticketId, {
        status: body.status,
        resolutionNote: body.resolutionNote,
      })
      if (res && res.ok !== false) guardService?.invalidate('ticket.update')
      return res
    }),

  ]
}
