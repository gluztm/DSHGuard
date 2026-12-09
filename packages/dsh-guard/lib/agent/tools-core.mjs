import { INSTALLER_URL, RELEASE_URL, applyScene, createSnapshot, deleteCustomScene, executeStorageCleanup, formatContextAuditText, formatHealthText, formatLogRadarText, formatMcpProbeText, formatProfileDiffText, formatScenesText, formatSnapshotsText, formatStorageHygieneText, inspectContextAudit, inspectHealth, inspectLogRadar, inspectProfileDiff, inspectSnapshots, inspectStorageHygiene, listScenes, locateGuardInstallation, normalizeProfileTarget, openGuard, previewSceneApply, probeMcpServers, resolveDshHome, restoreRecycleBatch, saveCustomScene } from '../inspector.mjs'

export function buildCoreTools(ctx, hostProfile, activeProfile, defineTool) {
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
  ]
}
