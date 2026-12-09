import assert from 'node:assert/strict'
import { EventEmitter } from 'node:events'
import { existsSync, mkdirSync, readFileSync, writeFileSync, mkdtempSync } from 'node:fs'
import { join, resolve } from 'node:path'
import zlib from 'node:zlib'
import {
  apply,
  approveAndExecuteChangePlan,
  calcXiyoujiBooks,
  calculateRequestCost,
  cancelChangePlan,
  collectUsageStats,
  createChangePlan,
  createEscalationTicket,
  estimateModelCostUsd,
  isDeepSeekPeakAt,
  isLocalOrigin,
  queryUsageRequests,
  readHealthSummaryProjection,
  suggestEscalationTickets,
  syncDshRequestIndex,
  updateEscalationTicket,
  writeHealthSummaryProjection,
} from '../lib/index.mjs'

export async function runHttpToolsSmoke(fx) {
  const { sandbox, dshHome, webDir, guardHome, secretToken } = fx
  const { mySkill, newKeyValue } = fx
  // 3. Verify Cordis apply(ctx) plugin wiring (13 tools, /guard command, 29 webServer HTTP routes)
  const registeredTools = []
  const registeredCommands = []
  const registeredRoutes = []
  const disposerCallbacks = []
  let mockRejection = 0
  const runEffect = (fn) => {
    const cleanup = typeof fn === 'function' ? fn() : null
    if (typeof cleanup === 'function') disposerCallbacks.push(cleanup)
    return () => {}
  }
  const mockCtxBase = {
    get(svc) {
      if (svc === 'connection') {
        return { requestRejection: () => mockRejection }
      }
      if (svc === 'loader' || svc === 'root') {
        throw new Error(`cannot get service "${svc}" without inject`)
      }
      return null
    },
    inject(deps, cb) {
      if (deps.includes('tools')) {
        cb({
          tools: { register: (def) => { registeredTools.push(def); return () => {} } },
          effect: runEffect,
        })
      }
      if (deps.includes('commands')) {
        cb({
          commands: { register: (cmd) => { registeredCommands.push(cmd); return () => {} } },
          effect: runEffect,
        })
      }
      if (deps.includes('webServer')) {
        cb({
          webServer: { register: (route) => { registeredRoutes.push(route); return () => {} } },
          effect: runEffect,
        })
      }
    },
  }
  const mockCtx = new Proxy(mockCtxBase, {
    get(target, prop) {
      if (prop === 'get' || prop === 'inject' || prop === 'effect') return target[prop]
      throw new Error(`cannot get property "${String(prop)}" without inject`)
    },
  })
  apply(mockCtx)
  assert.deepEqual(
    registeredTools.map((t) => t.name).sort(),
    [
      'dsh_guard_backup',
      'dsh_guard_blueprint',
      'dsh_guard_change_plan',
      'dsh_guard_context_audit',
      'dsh_guard_escalation_ticket',
      'dsh_guard_health_summary',
      'dsh_guard_log_radar',
      'dsh_guard_mcp_probe',
      'dsh_guard_model_routing',
      'dsh_guard_open',
      'dsh_guard_profile_diff',
      'dsh_guard_scenes',
      'dsh_guard_security_baseline',
      'dsh_guard_snapshots',
      'dsh_guard_status',
      'dsh_guard_storage_audit',
      'dsh_guard_usage_stats',
    ],
  )
  // Enforce strict @deepseek-ai/dsh-tools output JSON Schema subset on all 17 registered tools
  for (const toolDef of registeredTools) {
    const schema = toolDef?.output?.schema
    assert.ok(schema && schema.type === 'object', `${toolDef.name} must define object output schema`)
    assert.equal(schema.additionalProperties, false, `${toolDef.name} output schema must set additionalProperties: false`)
    for (const [propName, propDef] of Object.entries(schema.properties || {})) {
      assert.equal(propDef.required, true, `${toolDef.name}.${propName} must carry required: true`)
    }
  }
  assert.deepEqual(registeredCommands.map((c) => c.name), ['guard'])
  assert.deepEqual(
    registeredRoutes.map((r) => r.path).sort(),
    [
      '/api/dsh-guard/baseline',
      '/api/dsh-guard/blueprint/export',
      '/api/dsh-guard/blueprint/import',
      '/api/dsh-guard/blueprint/preview',
      '/api/dsh-guard/contract/plans',
      '/api/dsh-guard/contract/plans/approve',
      '/api/dsh-guard/contract/plans/cancel',
      '/api/dsh-guard/contract/plans/create',
      '/api/dsh-guard/contract/summary',
      '/api/dsh-guard/contract/tickets',
      '/api/dsh-guard/contract/tickets/create',
      '/api/dsh-guard/contract/tickets/update',
      '/api/dsh-guard/credential-key',
      '/api/dsh-guard/logs/radar',
      '/api/dsh-guard/mcp/probe',
      '/api/dsh-guard/mcp/timeout',
      '/api/dsh-guard/open',
      '/api/dsh-guard/overview',
      '/api/dsh-guard/profile-diff',
      '/api/dsh-guard/profile-sync',
      '/api/dsh-guard/repair-links',
      '/api/dsh-guard/routing',
      '/api/dsh-guard/routing/model-toggle',
      '/api/dsh-guard/routing/tune',
      '/api/dsh-guard/scenes',
      '/api/dsh-guard/scenes/apply',
      '/api/dsh-guard/scenes/delete',
      '/api/dsh-guard/scenes/preview',
      '/api/dsh-guard/scenes/save',
      '/api/dsh-guard/skills/toggle',
      '/api/dsh-guard/snapshots/create',
      '/api/dsh-guard/snapshots/pin',
      '/api/dsh-guard/snapshots/restore-config',
      '/api/dsh-guard/storage',
      '/api/dsh-guard/storage/recycle',
      '/api/dsh-guard/storage/restore',
      '/api/dsh-guard/toggle-entry',
      '/api/dsh-guard/usage',
      '/api/dsh-guard/usage/calc',
      '/api/dsh-guard/usage/pricing',
      '/api/dsh-guard/usage/pricing/save',
      '/api/dsh-guard/usage/requests',
    ],
  )

  function invokeMockHttp(routePath, method = 'GET', jsonBody = undefined) {
    return new Promise((resolvePromise) => {
      const pathname = routePath.split('?')[0]
      const route = registeredRoutes.find((r) => r.path === pathname)
      assert.ok(route, `Route ${pathname} should be registered`)
      const headers = {}
      const req = new EventEmitter()
      req.method = method
      req.url = routePath
      req.headers = {}
      const res = {
        statusCode: 200,
        setHeader(k, v) { headers[String(k).toLowerCase()] = v },
        end(body = '') {
          resolvePromise({ statusCode: res.statusCode, headers, body, json: body ? JSON.parse(body) : null })
        },
      }
      Promise.resolve(route.handler(req, res))
      queueMicrotask(() => {
        if (jsonBody !== undefined) {
          req.emit('data', Buffer.from(JSON.stringify(jsonBody), 'utf8'))
        }
        req.emit('end')
      })
    })
  }

  const prevDshHome = process.env.DSH_HOME
  const prevGuardHome = process.env.DSHGUARD_HOME
  const prevAppData = process.env.APPDATA
  const prevXdgConfig = process.env.XDG_CONFIG_HOME
  process.env.DSH_HOME = dshHome
  process.env.DSHGUARD_HOME = guardHome
  process.env.APPDATA = sandbox
  process.env.XDG_CONFIG_HOME = sandbox
  try {
    const toolStatus = await registeredTools.find((t) => t.name === 'dsh_guard_status').execute({})
    assert.equal(toolStatus.summary.includes(secretToken), false)
    const toolCtxAudit = await registeredTools.find((t) => t.name === 'dsh_guard_context_audit').execute({ target: 'web' })
    assert.ok(toolCtxAudit.estimatedBaseTokens > 0 && toolCtxAudit.summary.includes('上下文体检'))
    const toolMcpProbe = await registeredTools.find((t) => t.name === 'dsh_guard_mcp_probe').execute({ target: 'web' })
    assert.equal(toolMcpProbe.total, 5)
    assert.ok(toolMcpProbe.summary.includes('MCP 探活'))

    const toolBackup = await registeredTools.find((t) => t.name === 'dsh_guard_backup').execute({ target: 'web', reason: 'tool test' })
    assert.equal(toolBackup.ok, true)
    assert.equal(existsSync(join(dshHome, 'guard-snapshots', toolBackup.snapshotId, '.credentials.yaml')), false, 'Snapshots MUST NEVER copy .credentials.yaml!')

    const toolSnaps = await registeredTools.find((t) => t.name === 'dsh_guard_snapshots').execute({ limit: 15 })
    assert.ok(toolSnaps.total >= 3)
    const toolOpen = await registeredTools.find((t) => t.name === 'dsh_guard_open').execute({ launch: false })
    assert.equal(toolOpen.installed, process.platform === 'win32')
    assert.equal(toolOpen.launched, false)

    const toolScenes = await registeredTools.find((t) => t.name === 'dsh_guard_scenes').execute({ action: 'list', target: 'web' })
    assert.equal(toolScenes.ok, true)
    assert.ok(toolScenes.summary.includes('lean-coding'))

    const toolDiff = await registeredTools.find((t) => t.name === 'dsh_guard_profile_diff').execute({ source: 'web', target: 'desktop' })
    assert.equal(toolDiff.inSync, true)

    const toolStorage = await registeredTools.find((t) => t.name === 'dsh_guard_storage_audit').execute({ action: 'inspect' })
    assert.equal(toolStorage.ok, true)
    assert.ok(toolStorage.summary.includes('存储占用热点'))

    const toolRadar = await registeredTools.find((t) => t.name === 'dsh_guard_log_radar').execute({ hours: 24 })
    assert.equal(toolRadar.errorCount, 2)
    assert.equal(toolRadar.warnCount, 1)

    const toolRouting = await registeredTools.find((t) => t.name === 'dsh_guard_model_routing').execute({ action: 'inspect', target: 'web' })
    assert.equal(toolRouting.ok, true)
    assert.equal(toolRouting.providerCount, 1)

    const toolBaseline = await registeredTools.find((t) => t.name === 'dsh_guard_security_baseline').execute({ target: 'web' })
    assert.equal(toolBaseline.ok, true)
    assert.ok(toolBaseline.posture)

    const toolBlueprintExp = await registeredTools.find((t) => t.name === 'dsh_guard_blueprint').execute({ action: 'export', target: 'web' })
    assert.equal(toolBlueprintExp.ok, true)
    assert.ok(toolBlueprintExp.summary.includes('dsh-guard-sanitized-blueprint'))
    const toolBlueprintPrev = await registeredTools.find((t) => t.name === 'dsh_guard_blueprint').execute({
      action: 'preview',
      target: 'desktop',
      blueprintJson: toolBlueprintExp.summary,
    })
    assert.equal(toolBlueprintPrev.ok, true)

    // Phase 4 Governance Contract direct & Agent tool tests
    const projWrite = writeHealthSummaryProjection(dshHome, { target: 'web' })
    assert.equal(projWrite.ok, true)
    assert.equal(projWrite.summary.kind, 'dsh-guard-health-summary')
    const projStr = JSON.stringify(projWrite.summary)
    assert.equal(projStr.includes(dshHome), false, 'health-summary.json must never embed absolute dshHome path')
    assert.equal(projStr.includes(secretToken), false, 'health-summary.json must never embed secrets')
    const projRead = readHealthSummaryProjection(dshHome)
    assert.equal(projRead.ok, true)
    assert.equal(projRead.summary.companionVersion, '2.8.0')

    const planCreated = createChangePlan(dshHome, {
      operation: 'scene-apply',
      target: 'web',
      params: { sceneId: 'lean-coding' },
      reason: 'smoke plan approve',
    })
    assert.equal(planCreated.ok, true)
    assert.equal(planCreated.plan.status, 'pending')
    const planApproved = approveAndExecuteChangePlan(dshHome, planCreated.plan.planId, { approvedBy: 'smoke' })
    assert.equal(planApproved.ok, true)
    assert.equal(planApproved.plan.status, 'executed')
    assert.ok(planApproved.rollbackSnapshotId, 'Executed L2 plan must carry rollbackSnapshotId')
    const planReapprove = approveAndExecuteChangePlan(dshHome, planCreated.plan.planId, { approvedBy: 'smoke' })
    assert.equal(planReapprove.ok, false, 'Re-approving executed plan must fail')

    const planToCancel = createChangePlan(dshHome, { operation: 'repair-links', target: 'web', reason: 'smoke cancel' })
    assert.equal(planToCancel.ok, true)
    const planCancelled = cancelChangePlan(dshHome, planToCancel.plan.planId, { cancelledBy: 'smoke' })
    assert.equal(planCancelled.ok, true)
    assert.equal(planCancelled.plan.status, 'cancelled')

    const suggRes = suggestEscalationTickets(dshHome, { target: 'web' })
    assert.equal(suggRes.ok, true)
    const tktCreated = createEscalationTicket(dshHome, {
      category: 'process-unlock',
      priority: 'high',
      target: 'web',
      title: `Unlock ${dshHome}/profiles/web/node_modules with token ${secretToken}`,
    })
    assert.equal(tktCreated.ok, true)
    assert.equal(tktCreated.ticket.title.includes(dshHome), false, 'Ticket title must redact local dshHome path')
    assert.equal(tktCreated.ticket.title.includes(secretToken), false, 'Ticket title must redact secrets')
    const tktDup = createEscalationTicket(dshHome, {
      category: 'process-unlock',
      priority: 'high',
      target: 'web',
      title: tktCreated.ticket.title,
    })
    assert.equal(tktDup.deduplicated, true)
    const tktResolved = updateEscalationTicket(dshHome, tktCreated.ticket.ticketId, {
      status: 'resolved',
      resolutionNote: 'smoke closed',
    })
    assert.equal(tktResolved.ok, true)
    assert.equal(tktResolved.ticket.status, 'resolved')

    const toolSummary = await registeredTools.find((t) => t.name === 'dsh_guard_health_summary').execute({ target: 'web', write: true })
    assert.equal(toolSummary.ok, true)
    assert.ok(toolSummary.summary.includes('态势投影'))

    const toolPlanCreate = await registeredTools.find((t) => t.name === 'dsh_guard_change_plan').execute({
      action: 'create',
      target: 'web',
      operation: 'repair-links',
      reason: 'tool test plan',
    })
    assert.equal(toolPlanCreate.ok, true)
    const toolPlanCancel = await registeredTools.find((t) => t.name === 'dsh_guard_change_plan').execute({
      action: 'cancel',
      planId: toolPlanCreate.planId,
    })
    assert.equal(toolPlanCancel.ok, true)

    const toolTicketList = await registeredTools.find((t) => t.name === 'dsh_guard_escalation_ticket').execute({ action: 'list' })
    assert.equal(toolTicketList.ok, true)

    // Test slash command subcommands
    const guardCmd = registeredCommands[0]
    const cmdCtxOut = await guardCmd.handler({ rawInput: 'context' })
    assert.equal(cmdCtxOut.kind, 'success')
    const cmdMcpOut = await guardCmd.handler({ rawInput: 'mcp web' })
    assert.equal(cmdMcpOut.kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'scenes web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'diff web desktop' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'storage' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'logs 24' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'routing web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'baseline web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'blueprint web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'summary web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'plans' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'tickets' })).kind, 'success')
    const cmdUsageOut = await guardCmd.handler({ rawInput: 'usage 30d' })
    assert.equal(cmdUsageOut.kind, 'success')
    assert.ok(cmdUsageOut.text.includes('西游记'))

    // Usage telemetry unit + incremental cache + Agent tool + HTTP checks
    assert.equal(calcXiyoujiBooks(5_200_000_000), 6658)
    assert.ok(estimateModelCostUsd('deepseek-chat', 1_000_000, 1_000_000, 0, 0) > 0)
    const usageCold = collectUsageStats({ dshHome, range: 'all' })
    assert.equal(usageCold.ok, true)
    assert.equal(usageCold.scope, 'dsh-only')
    assert.equal(usageCold.overview.sessions, 2)
    assert.equal(usageCold.overview.totalTokens, 1_260_000)
    assert.equal(usageCold.heatmap.length, 182)
    assert.equal(usageCold.hourlySeries.length, 24)
    assert.equal(usageCold.projects.some((p) => p.name === 'AlphaApp'), true)
    assert.equal(JSON.stringify(usageCold).includes(sandbox), false, 'Usage stats MUST NEVER expose absolute directory paths')
    const usageWarm = collectUsageStats({ dshHome, range: 'all' })
    assert.equal(usageWarm.cacheStats.cacheHits, 2)
    const usageProj = collectUsageStats({ dshHome, range: 'all', project: 'BetaApp' })
    assert.equal(usageProj.overview.sessions, 1)
    assert.equal(usageProj.overview.subagentPct, 100)
    const toolUsage = await registeredTools.find((t) => t.name === 'dsh_guard_usage_stats').execute({ range: '30d' })
    assert.equal(toolUsage.ok, true)
    assert.equal(toolUsage.totalTokens, 1_260_000)
    const httpUsage = await invokeMockHttp('/api/dsh-guard/usage?range=30d', 'GET')
    assert.equal(httpUsage.statusCode, 200)
    assert.equal(httpUsage.json.overview.sessions, 2)

    // Pricing engine (DeepSeek peak/off-peak, weekend/holiday off-peak, CNY table, multiplier, local $0, HTTP routes)
    const monPeakMs = Date.parse('2026-10-12T10:30:00+08:00')
    const monOffMs = Date.parse('2026-10-12T20:30:00+08:00')
    const sunMs = Date.parse('2026-10-11T10:30:00+08:00')
    const holMs = Date.parse('2026-10-01T10:30:00+08:00')
    assert.equal(isDeepSeekPeakAt(monPeakMs), true)
    assert.equal(isDeepSeekPeakAt(monOffMs), false)
    assert.equal(isDeepSeekPeakAt(sunMs), false)
    assert.equal(isDeepSeekPeakAt(holMs), false)
    assert.equal(isLocalOrigin('ollama', 'qwen3.8-max'), true)
    const cOff = calculateRequestCost({ provider: 'deepseek-official', model: 'deepseek-v4.1-flash', input: 1_000_000, output: 1_000_000, atMs: monOffMs }, { currency: 'USD', peakPricingEnabled: true })
    const cPeak = calculateRequestCost({ provider: 'deepseek-official', model: 'deepseek-v4.1-flash', input: 1_000_000, output: 1_000_000, atMs: monPeakMs }, { currency: 'USD', peakPricingEnabled: true })
    const cCny = calculateRequestCost({ provider: 'deepseek-official', model: 'deepseek-v4.1-flash', input: 1_000_000, output: 1_000_000, atMs: monOffMs }, { currency: 'CNY', peakPricingEnabled: true, useOfficialCny: true })
    const cMult = calculateRequestCost({ provider: 'deepseek-official', model: 'deepseek-v4.1-flash', input: 1_000_000, output: 1_000_000, atMs: monOffMs }, { currency: 'USD', providerMultipliers: { 'deepseek-official': 0.5 } })
    const cLoc = calculateRequestCost({ provider: 'ollama', model: 'qwen3.8-max', input: 500_000, output: 100_000 }, { currency: 'USD' })
    assert.ok(Math.abs(cOff.costUsd - 0.75) < 1e-4)
    assert.ok(Math.abs(cPeak.costUsd - 1.50) < 1e-4)
    assert.ok(Math.abs(cCny.costCny - 5.0) < 1e-4)
    assert.ok(Math.abs(cMult.costUsd - 0.375) < 1e-4)
    assert.equal(cLoc.costUsd, 0)

    // Native DSH JSONL + Zstd parsing: seed exclusion, retry status capture, timing extraction, and HTTP /usage/requests & /usage/pricing
    const zstdSessIso = mkdtempSync(join(sandbox, 'zstd-iso-'))
    const zstdSessDir = join(zstdSessIso, 'sessions', 'ProjGamma', 'sess-gamma')
    mkdirSync(zstdSessDir, { recursive: true })
    const rawLines = [
      JSON.stringify({ type: 'session', version: 4, id: 'sess-gamma', createdAt: monOffMs, cwd: join(sandbox, 'ProjGamma'), seedLength: 2, isSeeded: true }),
      JSON.stringify({ type: 'assistant/message', seq: 1, time: monOffMs - 5000, data: { turn: 0, step: 1, usage: { inputTokens: 99999, outputTokens: 9999 }, message: { source: { provider: 'deepseek', model: 'deepseek-v4-pro' } } } }),
      JSON.stringify({ type: 'request/header', seq: 2, time: monOffMs + 10, data: { header: { config: { provider: 'deepseek-official', model: 'deepseek-v4.1-flash' } } } }),
      JSON.stringify({ type: 'step/start', seq: 3, time: monOffMs + 1000, data: { turn: 1, step: 1 } }),
      JSON.stringify({ type: 'assistant/message', seq: 4, time: monOffMs + 3500, data: { turn: 1, step: 1, usage: { inputTokens: 2000, outputTokens: 250, cacheReadTokens: 8000 }, stream: [{ type: 'chunk', time: monOffMs + 1800, chunk: { type: 'block-start' } }, { type: 'text-chunks', time0: monOffMs + 1800, index: 0, dt: [400, 800] }], message: { source: { provider: 'deepseek-official', model: 'deepseek-v4.1-flash', replayState: { response: { stopReason: 'stop' } } } } } }),
      JSON.stringify({ type: 'llm/retry', seq: 5, time: monOffMs + 4000, data: { turn: 1, step: 2, provider: 'deepseek-official', model: 'deepseek-v4.1-flash', failure: { statusCode: 429, code: 'RATE_LIMIT' } } }),
    ].join('\n') + '\n'
    const zstdBuf = typeof zlib.zstdCompressSync === 'function' ? zlib.zstdCompressSync(Buffer.from(rawLines, 'utf8')) : Buffer.from(rawLines, 'utf8')
    const zstdFileName = typeof zlib.zstdCompressSync === 'function' ? 'session.v4.jsonl.zstd' : 'session.v4.jsonl'
    writeFileSync(join(zstdSessDir, zstdFileName), zstdBuf)
    const impDir = join(zstdSessIso, 'sessions', 'ProjGamma', 'sess-imported')
    mkdirSync(impDir, { recursive: true })
    writeFileSync(join(impDir, 'session.jsonl'), JSON.stringify({ type: 'session', id: 'sess-imported', createdAt: monOffMs, importedFrom: 'external-app' }) + '\n' + JSON.stringify({ type: 'assistant/message', seq: 1, time: monOffMs + 100, data: { usage: { inputTokens: 50000, outputTokens: 5000 } } }) + '\n')

    const syncIso = syncDshRequestIndex({ dshHome: zstdSessIso, forceRefresh: true })
    assert.equal(syncIso.ok, true)
    assert.equal(syncIso.excludedImported, 1)
    assert.equal(syncIso.indexedSessions, 1)
    assert.equal(syncIso.indexedRequests, 2)
    const qIso = queryUsageRequests({ dshHome: zstdSessIso, status: 'ok', page: 1, pageSize: 10 })
    assert.equal(qIso.okCount, 1)
    assert.equal(qIso.errorCount, 1)
    assert.equal(qIso.items[0].input, 2000)
    assert.equal(qIso.items[0].output, 250)
    assert.ok(qIso.items[0].ttftSec > 0 && qIso.items[0].tokPerSec > 0, 'Must extract TTFT and decode throughput from stream timings')

    const httpReqs = await invokeMockHttp('/api/dsh-guard/usage/requests?status=ok&page=1&pageSize=10', 'GET')
    assert.equal(httpReqs.statusCode, 200)
    assert.equal(httpReqs.json.ok, true)
    assert.ok(httpReqs.json.items.length >= 1)
    const httpPricingGet = await invokeMockHttp('/api/dsh-guard/usage/pricing', 'GET')
    assert.equal(httpPricingGet.statusCode, 200)
    assert.ok(Array.isArray(httpPricingGet.json.catalog) && httpPricingGet.json.catalog.length >= 20)
    const httpPricingSave = await invokeMockHttp('/api/dsh-guard/usage/pricing/save', 'POST', { currency: 'CNY', usdToCnyRate: 7.3, providerMultipliers: { deepseek: 0.8 } })
    assert.equal(httpPricingSave.statusCode, 200)
    assert.equal(httpPricingSave.json.config.currency, 'CNY')
    assert.equal(httpPricingSave.json.config.usdToCnyRate, 7.3)
    const httpCalc = await invokeMockHttp('/api/dsh-guard/usage/calc', 'POST', { provider: 'deepseek', model: 'deepseek-v4.1-flash', input: 1_000_000, output: 1_000_000, peakMode: 'offPeak' })
    assert.equal(httpCalc.statusCode, 200)
    assert.ok(Math.abs(httpCalc.json.result.costCny - 4.0) < 1e-4)
    // Reset pricing currency back to USD cleanly for remaining assertions
    await invokeMockHttp('/api/dsh-guard/usage/pricing/save', 'POST', { currency: 'USD', usdToCnyRate: 7.2, providerMultipliers: {} })

    // Mutate cordis.patch.yml then verify HTTP snapshot diff + pin + config restore!
    const customMarker = '# modified-after-snapshot'
    writeFileSync(join(webDir, 'cordis.patch.yml'), `${readFileSync(join(webDir, 'cordis.patch.yml'), 'utf8')}${customMarker}\n`)

    const httpOverview = await invokeMockHttp('/api/dsh-guard/overview', 'GET')
    assert.equal(httpOverview.statusCode, 200)
    assert.equal(httpOverview.json.ok, true)
    assert.equal(httpOverview.json.version, '2.8.0')
    assert.ok(httpOverview.json.contractSummary && typeof httpOverview.json.contractSummary.pendingPlans === 'number')
    assert.ok(httpOverview.json.routingSummary && httpOverview.json.routingSummary.providerCount === 1)
    assert.ok(httpOverview.json.baselineSummary && httpOverview.json.baselineSummary.posture)
    assert.ok(httpOverview.json.sceneCount >= 3)
    assert.equal(httpOverview.json.logRadarSummary.errorCount, 2)
    assert.equal(httpOverview.json.activeProfile, 'web')
    assert.deepEqual(httpOverview.json.health.profileNames, ['web'])
    assert.equal(httpOverview.body.includes('headless'), false, 'Overview must not expose ignored headless folder')
    assert.equal(httpOverview.body.includes('custom-profile'), false, 'Overview must not expose ignored custom profile')
    assert.equal(httpOverview.body.includes(secretToken), false, 'Secret leaked via HTTP overview!')
    assert.equal(httpOverview.body.includes(newKeyValue), false, 'Written key leaked via HTTP overview!')
    const modifiedSnap = httpOverview.json.snapshots.snapshots.find((s) => s.id === toolBackup.snapshotId)
    assert.ok(modifiedSnap && modifiedSnap.changedCount >= 1, 'Live diff should detect modified cordis.patch.yml')

    // Repair-links HTTP endpoint MUST return HTTP 200 (never HTTP 400) even when unresolvable links remain
    const httpRepairDesktop = await invokeMockHttp('/api/dsh-guard/repair-links', 'POST', { target: 'desktop' })
    assert.equal(httpRepairDesktop.statusCode, 200)
    assert.equal(httpRepairDesktop.json.ok, true)
    assert.equal(httpRepairDesktop.json.allRepaired, false)
    assert.equal(httpRepairDesktop.json.unresolvableCount, 1)
    assert.ok(Array.isArray(httpRepairDesktop.json.unresolvedNames) && httpRepairDesktop.json.unresolvedNames.includes('orphan-unresolvable'))
    assert.ok(String(httpRepairDesktop.json.message || '').length > 0)

    const httpPin = await invokeMockHttp('/api/dsh-guard/snapshots/pin', 'POST', { snapshotId: toolBackup.snapshotId, pinned: true, pinLabel: 'HTTP置顶' })
    assert.equal(httpPin.statusCode, 200)
    assert.equal(httpPin.json.pinned, true)

    const httpProbe = await invokeMockHttp('/api/dsh-guard/mcp/probe', 'POST', { target: 'web' })
    assert.equal(httpProbe.statusCode, 200)
    assert.equal(httpProbe.json.total, 5)

    const httpTimeout = await invokeMockHttp('/api/dsh-guard/mcp/timeout', 'POST', { target: 'web', id: 'mcp-github', timeoutMs: 75000 })
    assert.equal(httpTimeout.statusCode, 200)
    assert.equal(httpTimeout.json.toolCallTimeoutMs, 75000)

    const httpSkillToggle = await invokeMockHttp('/api/dsh-guard/skills/toggle', 'POST', {
      skillId: mySkill.id,
      modelVisible: false,
    })
    assert.equal(httpSkillToggle.statusCode, 200)
    assert.equal(httpSkillToggle.json.skill.modelVisible, false)
    await invokeMockHttp('/api/dsh-guard/skills/toggle', 'POST', { skillId: mySkill.id, modelVisible: true })

    const httpRestore = await invokeMockHttp('/api/dsh-guard/snapshots/restore-config', 'POST', { snapshotId: toolBackup.snapshotId })
    assert.equal(httpRestore.statusCode, 200)
    assert.equal(httpRestore.json.ok, true)
    assert.ok(httpRestore.json.restoredFiles.includes('profiles/web/cordis.patch.yml'))
    assert.equal(readFileSync(join(webDir, 'cordis.patch.yml'), 'utf8').includes(customMarker), false)

    // HTTP blind write via POST route must not echo secret
    const httpCred = await invokeMockHttp('/api/dsh-guard/credential-key', 'POST', { key: 'CUSTOM_TOKEN_TEST', value: 'sec-http-never-echo-7766' })
    assert.equal(httpCred.statusCode, 200)
    assert.equal(httpCred.body.includes('sec-http-never-echo-7766'), false)

    const httpOpenGet = await invokeMockHttp('/api/dsh-guard/open', 'GET')
    assert.equal(httpOpenGet.statusCode, 405)

    // Verify all 11 new Phase 2 HTTP routes work & reject unauthenticated callers
    const httpScenes = await invokeMockHttp('/api/dsh-guard/scenes?target=web', 'GET')
    assert.equal(httpScenes.statusCode, 200)
    assert.equal(httpScenes.json.builtinCount, 3)

    const httpSceneSave = await invokeMockHttp('/api/dsh-guard/scenes/save', 'POST', { id: 'http-custom', name: 'HTTP Custom', target: 'web' })
    assert.equal(httpSceneSave.statusCode, 200)
    const httpScenePrev = await invokeMockHttp('/api/dsh-guard/scenes/preview', 'POST', { sceneId: 'lean-coding', target: 'web' })
    assert.equal(httpScenePrev.statusCode, 200)
    const httpSceneApply = await invokeMockHttp('/api/dsh-guard/scenes/apply', 'POST', { sceneId: 'creative-full', target: 'web', dryRun: true })
    assert.equal(httpSceneApply.statusCode, 200)
    assert.equal(httpSceneApply.json.dryRun, true)
    const httpSceneDel = await invokeMockHttp('/api/dsh-guard/scenes/delete', 'POST', { sceneId: 'http-custom' })
    assert.equal(httpSceneDel.statusCode, 200)

    const httpDiff = await invokeMockHttp('/api/dsh-guard/profile-diff?source=web&target=desktop', 'GET')
    assert.equal(httpDiff.statusCode, 200)
    const httpSyncDry = await invokeMockHttp('/api/dsh-guard/profile-sync', 'POST', { source: 'web', target: 'desktop', dryRun: true })
    assert.equal(httpSyncDry.statusCode, 200)

    const httpStorage = await invokeMockHttp('/api/dsh-guard/storage', 'GET')
    assert.equal(httpStorage.statusCode, 200)
    const httpRecycle = await invokeMockHttp('/api/dsh-guard/storage/recycle', 'POST', { buckets: ['cache', 'profile-bak'], dryRun: false })
    assert.equal(httpRecycle.statusCode, 200)
    assert.equal(httpRecycle.json.movedCount, 2)
    const httpRestoreRecycle = await invokeMockHttp('/api/dsh-guard/storage/restore', 'POST', { batchId: httpRecycle.json.batchId })
    assert.equal(httpRestoreRecycle.statusCode, 200)
    assert.equal(httpRestoreRecycle.json.restoredCount, 2)

    const httpRadar = await invokeMockHttp('/api/dsh-guard/logs/radar?hours=48', 'GET')
    assert.equal(httpRadar.statusCode, 200)
    assert.equal(httpRadar.json.errorCount, 2)

    // Verify all 7 new Phase 3 HTTP routes
    const httpRouting = await invokeMockHttp('/api/dsh-guard/routing?target=web', 'GET')
    assert.equal(httpRouting.statusCode, 200)
    assert.equal(httpRouting.json.summary.providerCount, 1)
    const httpModelToggleDry = await invokeMockHttp('/api/dsh-guard/routing/model-toggle', 'POST', {
      target: 'web',
      providerId: 'deepseek',
      modelId: 'deepseek-chat',
      disabled: true,
    })
    assert.equal(httpModelToggleDry.statusCode, 400, 'Disabling the sole model must fail cleanly with 400')
    const httpTuneDry = await invokeMockHttp('/api/dsh-guard/routing/tune', 'POST', {
      target: 'web',
      providerId: 'deepseek',
      reasoning: 'medium',
      cacheRetention: 'short',
      dryRun: true,
    })
    assert.equal(httpTuneDry.statusCode, 200)
    assert.equal(httpTuneDry.json.dryRun, true)

    const httpBaseline = await invokeMockHttp('/api/dsh-guard/baseline?target=web', 'GET')
    assert.equal(httpBaseline.statusCode, 200)
    assert.ok(httpBaseline.json.posture)

    const httpBpExport = await invokeMockHttp('/api/dsh-guard/blueprint/export?target=web', 'GET')
    assert.equal(httpBpExport.statusCode, 200)
    assert.equal(httpBpExport.json.blueprint.sanitized, true)

    const httpBpPrev = await invokeMockHttp('/api/dsh-guard/blueprint/preview', 'POST', {
      target: 'desktop',
      blueprint: httpBpExport.json.blueprint,
    })
    assert.equal(httpBpPrev.statusCode, 200)

    const httpBpImpDry = await invokeMockHttp('/api/dsh-guard/blueprint/import', 'POST', {
      target: 'desktop',
      blueprint: httpBpExport.json.blueprint,
      dryRun: true,
    })
    assert.equal(httpBpImpDry.statusCode, 200)
    assert.equal(httpBpImpDry.json.dryRun, true)

    // Verify all 8 new Phase 4 HTTP routes
    const httpContractSummary = await invokeMockHttp('/api/dsh-guard/contract/summary?target=web&refresh=1', 'GET')
    assert.equal(httpContractSummary.statusCode, 200)
    assert.equal(httpContractSummary.json.summary.kind, 'dsh-guard-health-summary')

    const httpPlanCreate = await invokeMockHttp('/api/dsh-guard/contract/plans/create', 'POST', {
      operation: 'repair-links',
      target: 'web',
      reason: 'http plan smoke',
    })
    assert.equal(httpPlanCreate.statusCode, 200)
    assert.equal(httpPlanCreate.json.plan.status, 'pending')

    const httpPlansList = await invokeMockHttp('/api/dsh-guard/contract/plans', 'GET')
    assert.equal(httpPlansList.statusCode, 200)
    assert.ok(httpPlansList.json.plans.some((p) => p.planId === httpPlanCreate.json.plan.planId))

    const httpPlanCancel = await invokeMockHttp('/api/dsh-guard/contract/plans/cancel', 'POST', {
      planId: httpPlanCreate.json.plan.planId,
    })
    assert.equal(httpPlanCancel.statusCode, 200)
    assert.equal(httpPlanCancel.json.plan.status, 'cancelled')

    const httpPlanCreateExec = await invokeMockHttp('/api/dsh-guard/contract/plans/create', 'POST', {
      operation: 'storage-recycle',
      target: 'web',
      params: { buckets: ['cache'] },
      reason: 'http approve smoke',
    })
    assert.equal(httpPlanCreateExec.statusCode, 200)
    const httpPlanApprove = await invokeMockHttp('/api/dsh-guard/contract/plans/approve', 'POST', {
      planId: httpPlanCreateExec.json.plan.planId,
    })
    assert.equal(httpPlanApprove.statusCode, 200)
    assert.equal(httpPlanApprove.json.plan.status, 'executed')

    const httpTicketCreate = await invokeMockHttp('/api/dsh-guard/contract/tickets/create', 'POST', {
      category: 'host-restart',
      priority: 'normal',
      target: 'web',
      title: 'HTTP smoke restart ticket',
    })
    assert.equal(httpTicketCreate.statusCode, 200)
    const httpTicketsList = await invokeMockHttp('/api/dsh-guard/contract/tickets?target=web', 'GET')
    assert.equal(httpTicketsList.statusCode, 200)
    assert.ok(Array.isArray(httpTicketsList.json.suggestions))
    const httpTicketUpdate = await invokeMockHttp('/api/dsh-guard/contract/tickets/update', 'POST', {
      ticketId: httpTicketCreate.json.ticket.ticketId,
      status: 'resolved',
      resolutionNote: 'http verified',
    })
    assert.equal(httpTicketUpdate.statusCode, 200)
    assert.equal(httpTicketUpdate.json.ticket.status, 'resolved')

    mockRejection = 401
    for (const [protectedPath, method] of [
      ['/api/dsh-guard/overview', 'GET'],
      ['/api/dsh-guard/toggle-entry', 'POST'],
      ['/api/dsh-guard/credential-key', 'POST'],
      ['/api/dsh-guard/snapshots/restore-config', 'POST'],
      ['/api/dsh-guard/snapshots/pin', 'POST'],
      ['/api/dsh-guard/mcp/probe', 'POST'],
      ['/api/dsh-guard/mcp/timeout', 'POST'],
      ['/api/dsh-guard/skills/toggle', 'POST'],
      ['/api/dsh-guard/scenes', 'GET'],
      ['/api/dsh-guard/scenes/preview', 'POST'],
      ['/api/dsh-guard/scenes/apply', 'POST'],
      ['/api/dsh-guard/scenes/save', 'POST'],
      ['/api/dsh-guard/scenes/delete', 'POST'],
      ['/api/dsh-guard/profile-diff', 'GET'],
      ['/api/dsh-guard/profile-sync', 'POST'],
      ['/api/dsh-guard/storage', 'GET'],
      ['/api/dsh-guard/storage/recycle', 'POST'],
      ['/api/dsh-guard/storage/restore', 'POST'],
      ['/api/dsh-guard/logs/radar', 'GET'],
      ['/api/dsh-guard/routing', 'GET'],
      ['/api/dsh-guard/routing/model-toggle', 'POST'],
      ['/api/dsh-guard/routing/tune', 'POST'],
      ['/api/dsh-guard/baseline', 'GET'],
      ['/api/dsh-guard/blueprint/export', 'GET'],
      ['/api/dsh-guard/blueprint/preview', 'POST'],
      ['/api/dsh-guard/blueprint/import', 'POST'],
      ['/api/dsh-guard/contract/summary', 'GET'],
      ['/api/dsh-guard/contract/plans', 'GET'],
      ['/api/dsh-guard/contract/plans/create', 'POST'],
      ['/api/dsh-guard/contract/plans/approve', 'POST'],
      ['/api/dsh-guard/contract/plans/cancel', 'POST'],
      ['/api/dsh-guard/contract/tickets', 'GET'],
      ['/api/dsh-guard/contract/tickets/create', 'POST'],
      ['/api/dsh-guard/contract/tickets/update', 'POST'],
    ]) {
      const denied = await invokeMockHttp(protectedPath, method, method === 'POST' ? {} : undefined)
      assert.equal(denied.statusCode, 401, `${protectedPath} must enforce 401 auth gate`)
    }
    mockRejection = 0
  } finally {
    if (prevDshHome === undefined) delete process.env.DSH_HOME
    else process.env.DSH_HOME = prevDshHome
    if (prevGuardHome === undefined) delete process.env.DSHGUARD_HOME
    else process.env.DSHGUARD_HOME = prevGuardHome
    if (prevAppData === undefined) delete process.env.APPDATA
    else process.env.APPDATA = prevAppData
    if (prevXdgConfig === undefined) delete process.env.XDG_CONFIG_HOME
    else process.env.XDG_CONFIG_HOME = prevXdgConfig
  }
}
