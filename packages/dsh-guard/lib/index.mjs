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
  collectUsageStats,
  formatUsageText,
  normalizeUsageRange,
  calcXiyoujiBooks,
  estimateModelCostUsd,
  queryUsageRequests,
  syncDshRequestIndex,
  loadPricingConfig,
  savePricingConfig,
  calculateRequestCost,
  listBuiltInPricingCatalog,
  isDeepSeekPeakAt,
  isLocalOrigin,
  sanitizePricingConfig,
  parseDshSessionLogBuffer,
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

import { buildCoreRoutes } from './http/routes-core.mjs'
import { buildGovernanceRoutes } from './http/routes-governance.mjs'
import { buildUsageRoutes } from './http/routes-usage.mjs'
import { buildCoreTools } from './agent/tools-core.mjs'
import { buildGovernanceTools } from './agent/tools-governance.mjs'
import { registerGuardCommand } from './agent/slash-guard.mjs'
import {
  GUARD_PIPE_A_PROVIDER_ID,
  GUARD_SATELLITE_ID,
  GUARD_SERVICE_API_VERSION,
  attachChiefBridge,
  createGuardPublicService,
} from './chief-bridge.mjs'

const name = 'dsh-guard'

function buildRouteTable(ctx, activeProfile = detectActiveProfile({ ctx }), guardService = null) {
  const hostProfile = normalizeProfileTarget(activeProfile) || 'web'
  return [
    ...buildCoreRoutes(ctx, hostProfile, guardService),
    ...buildGovernanceRoutes(ctx, hostProfile, guardService),
    ...buildUsageRoutes(ctx),
  ]
}

function buildToolDefinitions(ctx, activeProfile = detectActiveProfile({ ctx })) {
  const hostProfile = normalizeProfileTarget(activeProfile) || 'web'
  return [
    ...buildCoreTools(ctx, hostProfile, activeProfile, defineTool),
    ...buildGovernanceTools(ctx, hostProfile, activeProfile, defineTool),
  ]
}

export function apply(ctx) {
  let activeProfile = 'web'
  try {
    activeProfile = detectActiveProfile({ ctx })
  } catch {
    activeProfile = detectActiveProfile()
  }

  const guardService = createGuardPublicService({ ctx, activeProfile })
  try {
    if (ctx && typeof ctx.provide === 'function') {
      ctx.provide('dshGuard', guardService)
    }
  } catch {
    // Ignore when test mock ctx does not implement ctx.provide.
  }

  attachChiefBridge({ ctx, guardService, activeProfile })

  ctx.inject(['tools'], (toolsCtx) => {
    const definitions = buildToolDefinitions(ctx, activeProfile)
    const disposers = definitions.map((def) => toolsCtx.tools.register(def))
    toolsCtx.effect(() => () => {
      for (const dispose of disposers) {
        if (typeof dispose === 'function') dispose()
      }
    })
  })

  registerGuardCommand(ctx, activeProfile)


  ctx.inject(['webServer'], (webCtx) => {
    if (!webCtx || !webCtx.webServer || typeof webCtx.webServer.register !== 'function') return
    for (const route of buildRouteTable(ctx, activeProfile, guardService)) {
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
  collectUsageStats,
  formatUsageText,
  normalizeUsageRange,
  calcXiyoujiBooks,
  estimateModelCostUsd,
  queryUsageRequests,
  syncDshRequestIndex,
  loadPricingConfig,
  savePricingConfig,
  calculateRequestCost,
  listBuiltInPricingCatalog,
  isDeepSeekPeakAt,
  isLocalOrigin,
  sanitizePricingConfig,
  parseDshSessionLogBuffer,
  GUARD_SERVICE_API_VERSION,
  GUARD_SATELLITE_ID,
  GUARD_PIPE_A_PROVIDER_ID,
  createGuardPublicService,
  attachChiefBridge,
}
