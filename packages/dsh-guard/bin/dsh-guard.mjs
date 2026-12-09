#!/usr/bin/env node
import fs from 'node:fs'
import path from 'node:path'
import {
  PACKAGE_VERSION,
  applyBlueprintImport,
  applyScene,
  approveAndExecuteChangePlan,
  buildHealthSummaryProjection,
  cancelChangePlan,
  createChangePlan,
  createEscalationTicket,
  createSnapshot,
  detectActiveProfile,
  executeStorageCleanup,
  exportSanitizedBlueprint,
  formatBaselineText,
  formatBlueprintPlanText,
  formatChangePlansText,
  formatContextAuditText,
  formatHealthSummaryText,
  formatHealthText,
  formatLogRadarText,
  formatMcpProbeText,
  formatProfileDiffText,
  formatRoutingText,
  formatScenesText,
  formatSnapshotsText,
  formatStorageHygieneText,
  formatTicketsText,
  inspectContextAudit,
  inspectHealth,
  inspectLogRadar,
  inspectModelRouting,
  inspectProfileDiff,
  inspectSecurityBaseline,
  inspectSnapshots,
  inspectStorageHygiene,
  listChangePlans,
  listEscalationTickets,
  listScenes,
  normalizeProfileTarget,
  openGuard,
  planBlueprintImport,
  previewSceneApply,
  probeMcpServers,
  readAuditLog,
  repairBrokenModuleLinks,
  resolveDshHome,
  restoreRecycleBatch,
  suggestEscalationTickets,
  syncProfileSections,
  toggleModelEntry,
  tuneProviderRouting,
  updateEscalationTicket,
  writeHealthSummaryProjection,
  collectUsageStats,
  formatUsageText,
  loadPricingConfig,
  normalizeUsageRange,
  queryUsageRequests,
  syncDshRequestIndex,
} from '../lib/inspector.mjs'

function parseArgs(argv) {
  const opts = {
    command: 'status',
    json: false,
    launch: false,
    dryRun: false,
    sync: false,
    recycle: false,
    overwrite: false,
    target: '',
    diffSource: '',
    diffTarget: '',
    applySceneId: '',
    previewSceneId: '',
    restoreBatchId: '',
    toggleModel: '',
    toggleDisabled: null,
    tuneProvider: '',
    reasoning: undefined,
    cacheRetention: undefined,
    blueprintAction: '',
    subAction: '',
    subArgId: '',
    writeFlag: false,
    planOp: '',
    planScene: '',
    planReason: '',
    ticketCategory: '',
    ticketPriority: 'normal',
    ticketTitle: '',
    ticketDetail: '',
    ticketStatus: '',
    ticketNote: '',
    outFile: '',
    inFile: '',
    buckets: [],
    sections: [],
    hours: 168,
    minAgeDays: 0,
    limit: 20,
    range: 'all',
    project: '',
    refreshFlag: false,
    syncIndexFlag: false,
    requestsFlag: false,
    pricingFlag: false,
    reqStatus: 'all',
    reqProvider: '',
    reqModel: '',
    reqSearch: '',
    page: 1,
    dshHome: undefined,
    guardHome: undefined,
    help: false,
  }
  const positionals = []
  for (let i = 0; i < argv.length; i += 1) {
    const arg = argv[i]
    if (arg === '--json') {
      opts.json = true
    } else if (arg === '--launch') {
      opts.launch = true
    } else if (arg === '--dry-run') {
      opts.dryRun = true
    } else if (arg === '--sync') {
      opts.sync = true
    } else if (arg === '--recycle') {
      opts.recycle = true
    } else if (arg === '--overwrite') {
      opts.overwrite = true
    } else if (arg === '--write') {
      opts.writeFlag = true
    } else if (arg === '--refresh') {
      opts.refreshFlag = true
    } else if (arg === '--sync-index') {
      opts.syncIndexFlag = true
    } else if (arg === '--requests') {
      opts.requestsFlag = true
    } else if (arg === '--pricing') {
      opts.pricingFlag = true
    } else if (arg === '--provider' && i + 1 < argv.length) {
      opts.reqProvider = argv[++i]
    } else if (arg.startsWith('--provider=')) {
      opts.reqProvider = arg.slice('--provider='.length)
    } else if (arg === '--model' && i + 1 < argv.length) {
      opts.reqModel = argv[++i]
    } else if (arg.startsWith('--model=')) {
      opts.reqModel = arg.slice('--model='.length)
    } else if (arg === '--search' && i + 1 < argv.length) {
      opts.reqSearch = argv[++i]
    } else if (arg.startsWith('--search=')) {
      opts.reqSearch = arg.slice('--search='.length)
    } else if (arg === '--page' && i + 1 < argv.length) {
      opts.page = Number(argv[++i]) || 1
    } else if (arg.startsWith('--page=')) {
      opts.page = Number(arg.slice('--page='.length)) || 1
    } else if (arg === '--range' && i + 1 < argv.length) {
      opts.range = argv[++i]
    } else if (arg.startsWith('--range=')) {
      opts.range = arg.slice('--range='.length)
    } else if (arg === '--project' && i + 1 < argv.length) {
      opts.project = argv[++i]
    } else if (arg.startsWith('--project=')) {
      opts.project = arg.slice('--project='.length)
    } else if (arg === '--op' && i + 1 < argv.length) {
      opts.planOp = argv[++i]
    } else if (arg.startsWith('--op=')) {
      opts.planOp = arg.slice('--op='.length)
    } else if (arg === '--scene' && i + 1 < argv.length) {
      opts.planScene = argv[++i]
    } else if (arg.startsWith('--scene=')) {
      opts.planScene = arg.slice('--scene='.length)
    } else if (arg === '--reason' && i + 1 < argv.length) {
      opts.planReason = argv[++i]
    } else if (arg.startsWith('--reason=')) {
      opts.planReason = arg.slice('--reason='.length)
    } else if (arg === '--category' && i + 1 < argv.length) {
      opts.ticketCategory = argv[++i]
    } else if (arg.startsWith('--category=')) {
      opts.ticketCategory = arg.slice('--category='.length)
    } else if (arg === '--priority' && i + 1 < argv.length) {
      opts.ticketPriority = argv[++i]
    } else if (arg.startsWith('--priority=')) {
      opts.ticketPriority = arg.slice('--priority='.length)
    } else if (arg === '--title' && i + 1 < argv.length) {
      opts.ticketTitle = argv[++i]
    } else if (arg.startsWith('--title=')) {
      opts.ticketTitle = arg.slice('--title='.length)
    } else if (arg === '--detail' && i + 1 < argv.length) {
      opts.ticketDetail = argv[++i]
    } else if (arg.startsWith('--detail=')) {
      opts.ticketDetail = arg.slice('--detail='.length)
    } else if (arg === '--status' && i + 1 < argv.length) {
      opts.ticketStatus = argv[++i]
    } else if (arg.startsWith('--status=')) {
      opts.ticketStatus = arg.slice('--status='.length)
    } else if (arg === '--note' && i + 1 < argv.length) {
      opts.ticketNote = argv[++i]
    } else if (arg.startsWith('--note=')) {
      opts.ticketNote = arg.slice('--note='.length)
    } else if (arg === '--disabled') {
      opts.toggleDisabled = true
    } else if (arg === '--enabled') {
      opts.toggleDisabled = false
    } else if (arg === '-h' || arg === '--help') {
      opts.help = true
    } else if (arg === '--toggle' && i + 1 < argv.length) {
      opts.toggleModel = argv[++i]
    } else if (arg.startsWith('--toggle=')) {
      opts.toggleModel = arg.slice('--toggle='.length)
    } else if (arg === '--tune' && i + 1 < argv.length) {
      opts.tuneProvider = argv[++i]
    } else if (arg.startsWith('--tune=')) {
      opts.tuneProvider = arg.slice('--tune='.length)
    } else if (arg === '--reasoning' && i + 1 < argv.length) {
      opts.reasoning = argv[++i]
    } else if (arg.startsWith('--reasoning=')) {
      opts.reasoning = arg.slice('--reasoning='.length)
    } else if (arg === '--cache' && i + 1 < argv.length) {
      opts.cacheRetention = argv[++i]
    } else if (arg.startsWith('--cache=')) {
      opts.cacheRetention = arg.slice('--cache='.length)
    } else if (arg === '--out' && i + 1 < argv.length) {
      opts.outFile = argv[++i]
    } else if (arg.startsWith('--out=')) {
      opts.outFile = arg.slice('--out='.length)
    } else if (arg === '--in' && i + 1 < argv.length) {
      opts.inFile = argv[++i]
    } else if (arg.startsWith('--in=')) {
      opts.inFile = arg.slice('--in='.length)
    } else if (arg === '--target' && i + 1 < argv.length) {
      opts.target = argv[++i]
    } else if (arg.startsWith('--target=')) {
      opts.target = arg.slice('--target='.length)
    } else if (arg === '--limit' && i + 1 < argv.length) {
      opts.limit = Number(argv[++i]) || 20
    } else if (arg.startsWith('--limit=')) {
      opts.limit = Number(arg.slice('--limit='.length)) || 20
    } else if (arg === '--hours' && i + 1 < argv.length) {
      opts.hours = Number(argv[++i]) || 168
    } else if (arg.startsWith('--hours=')) {
      opts.hours = Number(arg.slice('--hours='.length)) || 168
    } else if (arg === '--min-age' && i + 1 < argv.length) {
      opts.minAgeDays = Number(argv[++i]) || 0
    } else if (arg.startsWith('--min-age=')) {
      opts.minAgeDays = Number(arg.slice('--min-age='.length)) || 0
    } else if (arg === '--apply' && i + 1 < argv.length) {
      opts.applySceneId = argv[++i]
    } else if (arg.startsWith('--apply=')) {
      opts.applySceneId = arg.slice('--apply='.length)
    } else if (arg === '--preview' && i + 1 < argv.length) {
      opts.previewSceneId = argv[++i]
    } else if (arg.startsWith('--preview=')) {
      opts.previewSceneId = arg.slice('--preview='.length)
    } else if (arg === '--restore' && i + 1 < argv.length) {
      opts.restoreBatchId = argv[++i]
    } else if (arg.startsWith('--restore=')) {
      opts.restoreBatchId = arg.slice('--restore='.length)
    } else if (arg === '--buckets' && i + 1 < argv.length) {
      opts.buckets = argv[++i].split(',').map((s) => s.trim()).filter(Boolean)
    } else if (arg.startsWith('--buckets=')) {
      opts.buckets = arg.slice('--buckets='.length).split(',').map((s) => s.trim()).filter(Boolean)
    } else if (arg === '--sections' && i + 1 < argv.length) {
      opts.sections = argv[++i].split(',').map((s) => s.trim()).filter(Boolean)
    } else if (arg.startsWith('--sections=')) {
      opts.sections = arg.slice('--sections='.length).split(',').map((s) => s.trim()).filter(Boolean)
    } else if (arg === '--dsh-home' && i + 1 < argv.length) {
      opts.dshHome = argv[++i]
    } else if (arg.startsWith('--dsh-home=')) {
      opts.dshHome = arg.slice('--dsh-home='.length)
    } else if (arg === '--guard-home' && i + 1 < argv.length) {
      opts.guardHome = argv[++i]
    } else if (arg.startsWith('--guard-home=')) {
      opts.guardHome = arg.slice('--guard-home='.length)
    } else if (!arg.startsWith('-')) {
      positionals.push(arg)
    }
  }
  if (positionals.length > 0) {
    opts.command = positionals[0].toLowerCase()
  }
  if (
    positionals.length > 1 &&
    (opts.command === 'backup' ||
      opts.command === 'repair' ||
      opts.command === 'context' ||
      opts.command === 'mcp-probe' ||
      opts.command === 'scenes' ||
      opts.command === 'routing' ||
      opts.command === 'baseline')
  ) {
    opts.target = positionals[1]
  }
  if (opts.command === 'diff') {
    if (positionals[1]) opts.diffSource = positionals[1]
    if (positionals[2]) opts.diffTarget = positionals[2]
  }
  if (opts.command === 'blueprint' || opts.command === 'bp') {
    if (positionals[1]) opts.blueprintAction = positionals[1].toLowerCase()
  }
  if (opts.command === 'plans' || opts.command === 'plan' || opts.command === 'tickets' || opts.command === 'ticket') {
    if (positionals[1]) opts.subAction = positionals[1].toLowerCase()
    if (positionals[2]) opts.subArgId = positionals[2]
  }
  if (opts.command === 'summary' && positionals[1]) {
    opts.target = positionals[1]
  }
  if ((opts.command === 'usage' || opts.command === 'stats') && positionals[1]) {
    opts.range = positionals[1]
  }
  return opts
}

function resolveCliTarget(rawTarget, dshHome) {
  const explicit = normalizeProfileTarget(rawTarget)
  if (explicit) return explicit
  return detectActiveProfile({ dshHome, preferExistingOnCli: true })
}

function printHelp() {
  console.log(
    [
      `dsh-guard v${PACKAGE_VERSION} — DSH 单端自动感知伴生管理工具`,
      '',
      '用法:',
      '  dsh-guard status [--target desktop|web] [--dsh-home PATH] [--json]',
      '  dsh-guard usage [all|30d|7d|24h] [--range R] [--project NAME] [--limit N] [--requests] [--sync-index] [--pricing] [--refresh] [--json]',
      '  dsh-guard context [--target desktop|web] [--dsh-home PATH] [--json]',
      '  dsh-guard mcp-probe [--target desktop|web] [--dsh-home PATH] [--json]',
      '  dsh-guard scenes [--target desktop|web] [--preview ID | --apply ID] [--dry-run] [--json]',
      '  dsh-guard diff [desktop|web] [web|desktop] [--sections s1,s2] [--sync] [--dry-run] [--json]',
      '  dsh-guard storage [--recycle --buckets cache,profile-bak --min-age N | --restore ID] [--dry-run] [--json]',
      '  dsh-guard logs [--hours N] [--limit N] [--dsh-home PATH] [--json]',
      '  dsh-guard routing [--target desktop|web] [--toggle prov/model --disabled|--enabled] [--tune prov --reasoning LVL --cache MODE] [--dry-run] [--json]',
      '  dsh-guard baseline [--target desktop|web|all] [--dsh-home PATH] [--json]',
      '  dsh-guard blueprint [export|preview|import] [--target desktop|web] [--out FILE | --in FILE] [--sections s1,s2] [--overwrite] [--dry-run] [--json]',
      '  dsh-guard summary [--target desktop|web] [--write] [--json]',
      '  dsh-guard plans [list|create|approve ID|cancel ID] [--op OP] [--scene ID] [--target desktop|web] [--json]',
      '  dsh-guard tickets [list|suggest|create|update ID] [--category CAT] [--title TXT] [--status ST] [--json]',
      '  dsh-guard snapshots [--target desktop|web] [--limit N] [--json]',
      '  dsh-guard backup [desktop|web] [--dsh-home PATH] [--json]',
      '  dsh-guard repair [desktop|web] [--dsh-home PATH] [--json]',
      '  dsh-guard audit [--limit N] [--dsh-home PATH] [--json]',
      '  dsh-guard open [--launch] [--json]',
    ].join('\n'),
  )
}

async function main() {
  const opts = parseArgs(process.argv.slice(2))
  if (opts.help || opts.command === 'help') {
    printHelp()
    return
  }

  const dshHome = resolveDshHome(opts.dshHome)
  const activeTarget = resolveCliTarget(opts.target, dshHome)

  if (opts.command === 'snapshots' || opts.command === 'snap') {
    const report = inspectSnapshots({
      dshHome,
      guardHome: opts.guardHome,
      target: activeTarget,
      limit: opts.limit,
    })
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatSnapshotsText(report))
    return
  }

  if (opts.command === 'context' || opts.command === 'ctx') {
    const health = inspectHealth({ dshHome, guardHome: opts.guardHome, activeProfile: activeTarget })
    const report = inspectContextAudit(dshHome, health, activeTarget)
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatContextAuditText(report))
    return
  }

  if (opts.command === 'mcp-probe' || opts.command === 'mcp') {
    const health = inspectHealth({ dshHome, guardHome: opts.guardHome, activeProfile: activeTarget })
    const report = await probeMcpServers(dshHome, health.extensions, activeTarget)
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatMcpProbeText(report))
    return
  }

  if (opts.command === 'scenes' || opts.command === 'scene') {
    if (opts.previewSceneId) {
      const res = previewSceneApply(dshHome, opts.previewSceneId, { target: activeTarget })
      console.log(
        opts.json
          ? JSON.stringify(res, null, 2)
          : res.ok
            ? `场景「${res.scene.name}」Dry-Run (${res.target}): 插件 ${res.pluginChanges.length}，MCP ${res.mcpChanges.length}，技能 ${res.skillChanges.length}`
            : res.error,
      )
      if (!res.ok) process.exitCode = 1
      return
    }
    if (opts.applySceneId) {
      const res = applyScene(dshHome, opts.applySceneId, { target: activeTarget, dryRun: opts.dryRun })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? (res.restartHint || res.scene.name) : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    const report = listScenes(dshHome, { target: activeTarget })
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatScenesText(report))
    return
  }

  if (opts.command === 'diff') {
    const source = normalizeProfileTarget(opts.diffSource) || activeTarget
    const target = normalizeProfileTarget(opts.diffTarget) || (source === 'desktop' ? 'web' : 'desktop')
    const sections = opts.sections.length > 0 ? opts.sections : undefined
    if (opts.sync) {
      const res = syncProfileSections(dshHome, { source, target, sections, dryRun: opts.dryRun })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? (res.restartHint || `Dry-Run 预计变更 ${res.changeCount} 项`) : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    const report = inspectProfileDiff(dshHome, { source, target, sections })
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatProfileDiffText(report))
    if (!report.ok) process.exitCode = 1
    return
  }

  if (opts.command === 'storage' || opts.command === 'disk') {
    if (opts.restoreBatchId) {
      const res = restoreRecycleBatch(dshHome, opts.restoreBatchId)
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? res.message : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    if (opts.recycle || opts.dryRun) {
      const res = executeStorageCleanup(dshHome, {
        buckets: opts.buckets.length > 0 ? opts.buckets : undefined,
        minAgeDays: opts.minAgeDays,
        dryRun: opts.dryRun,
      })
      console.log(
        opts.json
          ? JSON.stringify(res, null, 2)
          : res.ok
            ? (res.dryRun ? `Dry-Run 预计清理 ${res.itemCount} 文件 (${res.humanTotalSize})` : res.message)
            : res.error,
      )
      if (!res.ok) process.exitCode = 1
      return
    }
    const report = inspectStorageHygiene(dshHome)
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatStorageHygieneText(report))
    return
  }

  if (opts.command === 'logs' || opts.command === 'radar') {
    const report = inspectLogRadar(dshHome, { hours: opts.hours, maxGroups: opts.limit })
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatLogRadarText(report))
    return
  }

  if (opts.command === 'routing' || opts.command === 'models') {
    if (opts.toggleModel) {
      const slashIdx = opts.toggleModel.indexOf('/')
      const providerId = slashIdx > 0 ? opts.toggleModel.slice(0, slashIdx) : ''
      const modelId = slashIdx > 0 ? opts.toggleModel.slice(slashIdx + 1) : ''
      const disabled = opts.toggleDisabled !== null ? opts.toggleDisabled : true
      const res = toggleModelEntry(dshHome, {
        target: activeTarget,
        providerId,
        modelId,
        disabled,
        dryRun: opts.dryRun,
      })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? (res.restartHint || res.message) : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    if (opts.tuneProvider) {
      const res = tuneProviderRouting(dshHome, {
        target: activeTarget,
        providerId: opts.tuneProvider,
        reasoning: opts.reasoning,
        cacheRetention: opts.cacheRetention,
        dryRun: opts.dryRun,
      })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? (res.restartHint || res.message) : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    const report = inspectModelRouting(dshHome, { target: activeTarget })
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatRoutingText(report))
    return
  }

  if (opts.command === 'baseline' || opts.command === 'sec' || opts.command === 'security') {
    const rawT = String(opts.target || '').trim().toLowerCase()
    const baseTarget = rawT === 'all' ? 'all' : activeTarget
    const report = inspectSecurityBaseline(dshHome, { target: baseTarget })
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatBaselineText(report))
    return
  }

  if (opts.command === 'blueprint' || opts.command === 'bp') {
    const act = opts.blueprintAction || 'export'
    if (act === 'preview' || act === 'import') {
      if (!opts.inFile) {
        console.error('请通过 --in FILE 指定脱敏蓝图 JSON 文件路径')
        process.exitCode = 1
        return
      }
      const blueprint = JSON.parse(fs.readFileSync(path.resolve(opts.inFile), 'utf8'))
      const sections = opts.sections.length > 0 ? opts.sections : undefined
      const res =
        act === 'preview'
          ? planBlueprintImport(dshHome, blueprint, { target: activeTarget, sections, overwrite: opts.overwrite })
          : applyBlueprintImport(dshHome, blueprint, {
              target: activeTarget,
              sections,
              overwrite: opts.overwrite,
              dryRun: opts.dryRun,
            })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? (res.restartHint || formatBlueprintPlanText(res)) : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    const res = exportSanitizedBlueprint(dshHome, {
      target: activeTarget,
      saveToFile: Boolean(opts.outFile),
      outPath: opts.outFile || undefined,
    })
    if (!res.ok) {
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.error)
      process.exitCode = 1
      return
    }
    console.log(
      opts.json
        ? JSON.stringify(res.blueprint, null, 2)
        : res.savedPath
          ? `已导出脱敏蓝图至 ${res.savedPath} (${res.blueprint.providers.length} 提供商, ${res.blueprint.mcpServers.length} MCP)`
          : JSON.stringify(res.blueprint, null, 2),
    )
    return
  }

  if (opts.command === 'summary') {
    const res = opts.writeFlag
      ? writeHealthSummaryProjection(dshHome, { target: activeTarget })
      : { ok: true, relPath: 'guard-state/health-summary.json', summary: buildHealthSummaryProjection(dshHome, { target: activeTarget }) }
    console.log(opts.json ? JSON.stringify(res, null, 2) : formatHealthSummaryText(res.summary))
    return
  }

  if (opts.command === 'plans' || opts.command === 'plan') {
    const act = opts.subAction || 'list'
    if (act === 'create') {
      const params = opts.planScene ? { sceneId: opts.planScene } : {}
      const res = createChangePlan(dshHome, {
        operation: opts.planOp || (opts.planScene ? 'scene-apply' : 'repair-links'),
        target: activeTarget,
        params,
        reason: opts.planReason || 'CLI dsh-guard plans create',
        requestedBy: 'cli',
      })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? `已创建变更单 ${res.plan.planId}: ${res.plan.summary}` : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    if (act === 'approve') {
      const res = approveAndExecuteChangePlan(dshHome, opts.subArgId, { approvedBy: 'cli' })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? res.message : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    if (act === 'cancel') {
      const res = cancelChangePlan(dshHome, opts.subArgId, { cancelledBy: 'cli', reason: opts.planReason })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? `已取消变更单 ${res.plan.planId}` : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    const report = listChangePlans(dshHome, { limit: opts.limit })
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatChangePlansText(report))
    return
  }

  if (opts.command === 'tickets' || opts.command === 'ticket') {
    const act = opts.subAction || 'list'
    if (act === 'suggest') {
      const res = suggestEscalationTickets(dshHome, { target: activeTarget })
      console.log(
        opts.json
          ? JSON.stringify(res, null, 2)
          : res.suggestions.length === 0
            ? '当前运行端暂无带外工单建议。'
            : res.suggestions.map((s, idx) => `${idx + 1}. [${s.category}/${s.priority}] ${s.title}`).join('\n'),
      )
      return
    }
    if (act === 'create') {
      const res = createEscalationTicket(dshHome, {
        category: opts.ticketCategory || 'host-restart',
        priority: opts.ticketPriority || 'normal',
        target: activeTarget,
        title: opts.ticketTitle,
        detail: opts.ticketDetail,
        requestedBy: 'cli',
      })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? `已创建带外工单 ${res.ticket.ticketId}: ${res.ticket.title}` : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    if (act === 'update') {
      const res = updateEscalationTicket(dshHome, opts.subArgId, {
        status: opts.ticketStatus || 'resolved',
        resolutionNote: opts.ticketNote,
      })
      console.log(opts.json ? JSON.stringify(res, null, 2) : res.ok ? `已更新工单 ${res.ticket.ticketId} -> ${res.ticket.status}` : res.error)
      if (!res.ok) process.exitCode = 1
      return
    }
    const report = listEscalationTickets(dshHome, { limit: opts.limit })
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatTicketsText(report))
    return
  }

  if (opts.command === 'audit') {
    const records = readAuditLog(dshHome, opts.limit)
    if (opts.json) {
      console.log(JSON.stringify({ total: records.length, records }, null, 2))
    } else if (records.length === 0) {
      console.log('暂无变更审计记录。')
    } else {
      for (const r of records) {
        console.log(`[${r.ts}] (${r.action}/${r.target}) ${r.summary}${r.snapshotId ? ` [snap=${r.snapshotId}]` : ''}`)
      }
    }
    return
  }

  if (opts.command === 'backup') {
    const res = createSnapshot(dshHome, activeTarget, 'manual', 'CLI dsh-guard backup')
    if (opts.json) {
      console.log(JSON.stringify(res, null, 2))
    } else {
      console.log(`已创建配置快照 ${res.snapshot.id}（${res.snapshot.target} · ${res.snapshot.itemCount} 个文件）`)
    }
    return
  }

  if (opts.command === 'repair') {
    const res = repairBrokenModuleLinks(dshHome, activeTarget)
    if (opts.json) {
      console.log(JSON.stringify(res, null, 2))
    } else {
      console.log(res.message || `断链修复 (${res.target}): 已修复 ${res.repairedCount}，未解析 ${res.unresolvableCount}`)
    }
    return
  }

  if (opts.command === 'open') {
    const res = openGuard({ guardHome: opts.guardHome, launch: opts.launch })
    console.log(opts.json ? JSON.stringify(res, null, 2) : res.message)
    return
  }

  if (opts.command === 'usage' || opts.command === 'stats') {
    if (opts.syncIndexFlag) {
      const syncRes = syncDshRequestIndex({ dshHome, forceRefresh: opts.refreshFlag })
      console.log(opts.json ? JSON.stringify(syncRes, null, 2) : `DSH 请求索引已同步：${syncRes.indexedSessions} 个会话 / ${syncRes.indexedRequests} 条请求（耗时 ${syncRes.elapsedMs}ms）`)
      return
    }
    if (opts.pricingFlag) {
      const cfg = loadPricingConfig(dshHome)
      console.log(opts.json ? JSON.stringify(cfg, null, 2) : `币种=${cfg.currency} · 汇率=${cfg.usdToCnyRate} · 峰谷=${cfg.peakPricingEnabled}`)
      return
    }
    if (opts.requestsFlag) {
      const reqRes = queryUsageRequests({
        dshHome,
        range: normalizeUsageRange(opts.range),
        project: opts.project,
        provider: opts.reqProvider,
        model: opts.reqModel,
        status: opts.ticketStatus || opts.reqStatus || 'all',
        search: opts.reqSearch,
        page: opts.page,
        pageSize: Math.max(10, opts.limit || 25),
        forceRefresh: opts.refreshFlag,
      })
      if (opts.json) {
        console.log(JSON.stringify(reqRes, null, 2))
      } else {
        console.log(`DSH 请求日志（共 ${reqRes.total} 条，成功 ${reqRes.okCount}，失败/重试 ${reqRes.errorCount}，第 ${reqRes.page}/${reqRes.totalPages} 页）`)
        for (const r of reqRes.items) {
          console.log(`  [${new Date(r.at).toISOString()}] ${r.source} | ${r.provider}/${r.model} | ${r.statusCode || r.errorCode} | ${reqRes.currencySymbol}${r.cost.toFixed(4)} | in=${r.input} out=${r.output} hit=${r.cacheRead}`)
        }
      }
      return
    }
    const report = collectUsageStats({
      dshHome,
      range: normalizeUsageRange(opts.range),
      project: opts.project,
      limitLogs: Math.max(20, opts.limit || 200),
      forceRefresh: opts.refreshFlag,
    })
    console.log(opts.json ? JSON.stringify(report, null, 2) : formatUsageText(report))
    return
  }

  const health = inspectHealth({ dshHome, guardHome: opts.guardHome, activeProfile: activeTarget })
  console.log(opts.json ? JSON.stringify(health, null, 2) : formatHealthText(health))
}

main().catch((err) => {
  console.error(err instanceof Error ? err.message : String(err))
  process.exitCode = 1
})
