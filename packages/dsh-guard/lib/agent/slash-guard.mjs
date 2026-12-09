import { INSTALLER_URL, applyScene, approveAndExecuteChangePlan, cancelChangePlan, collectUsageStats, createSnapshot, exportSanitizedBlueprint, formatBaselineText, formatChangePlansText, formatContextAuditText, formatHealthSummaryText, formatHealthText, formatLogRadarText, formatMcpProbeText, formatProfileDiffText, formatRoutingText, formatScenesText, formatSnapshotsText, formatStorageHygieneText, formatTicketsText, formatUsageText, inspectContextAudit, inspectHealth, inspectLogRadar, inspectModelRouting, inspectProfileDiff, inspectSecurityBaseline, inspectSnapshots, inspectStorageHygiene, listChangePlans, listEscalationTickets, listScenes, normalizeProfileTarget, normalizeUsageRange, openGuard, previewSceneApply, probeMcpServers, resolveDshHome, suggestEscalationTickets, writeHealthSummaryProjection } from '../inspector.mjs'

export function registerGuardCommand(ctx, activeProfile) {
  ctx.inject(['commands'], (cmdCtx) => {
    const dispose = cmdCtx.commands.register({
      name: 'guard',
      description: 'DSH 守护伴生命令：/guard [status|usage|context|mcp|scenes|diff|storage|logs|routing|baseline|blueprint|summary|plans|tickets|snapshots|backup|open]',
      input: { hint: '[status|usage|context|mcp|scenes|diff|storage|logs|routing|baseline|blueprint|summary|plans|tickets|snapshots|backup|open]' },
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
        if (sub === 'usage' || sub === 'stats') {
          const range = normalizeUsageRange(parts[1] || 'all')
          const report = collectUsageStats({ dshHome: resolveDshHome(), range })
          return { kind: 'success', text: formatUsageText(report) }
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
}
