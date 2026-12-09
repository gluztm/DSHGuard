import { BLUEPRINT_SECTIONS, applyBlueprintImport, approveAndExecuteChangePlan, buildHealthSummaryProjection, cancelChangePlan, collectUsageStats, createChangePlan, createEscalationTicket, exportSanitizedBlueprint, formatBaselineText, formatBlueprintPlanText, formatChangePlansText, formatHealthSummaryText, formatRoutingText, formatTicketsText, formatUsageText, inspectModelRouting, inspectSecurityBaseline, listChangePlans, listEscalationTickets, normalizeProfileTarget, normalizeUsageRange, planBlueprintImport, resolveDshHome, suggestEscalationTickets, toggleModelEntry, tuneProviderRouting, updateEscalationTicket, writeHealthSummaryProjection } from '../inspector.mjs'

export function buildGovernanceTools(ctx, hostProfile, activeProfile, defineTool) {
  return [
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

    defineTool({
      name: 'dsh_guard_usage_stats',
      description:
        'Read-only local token, cost, cache hit rate, activity heatmap, hourly distribution, and per-model/provider latency statistics aggregated from local DSH session projection caches.',
      parameters: {
        range: {
          type: 'string',
          enum: ['all', '30d', '7d', '24h'],
          description: 'Optional time window: all, 30d, 7d, or 24h. Defaults to all.',
        },
        project: {
          type: 'string',
          description: 'Optional project folder basename filter. Leave empty for all projects.',
        },
        refresh: {
          type: 'boolean',
          description: 'Rebuild incremental usage cache from disk when true.',
        },
      },
      output: {
        schema: {
          type: 'object',
          additionalProperties: false,
          properties: {
            ok: { type: 'boolean', required: true },
            range: { type: 'string', required: true },
            sessions: { type: 'integer', required: true },
            messages: { type: 'integer', required: true },
            totalTokens: { type: 'integer', required: true },
            realConsumedTokens: { type: 'integer', required: true },
            cacheHitRate: { type: 'number', required: true },
            totalCostUsd: { type: 'number', required: true },
            totalCostCny: { type: 'number', required: true },
            currency: { type: 'string', required: true },
            requestLogTotal: { type: 'integer', required: true },
            xiyoujiBooks: { type: 'integer', required: true },
            topModel: { type: 'string', required: true },
            summary: { type: 'string', required: true },
          },
        },
        render: (_args, value) => [{ type: 'text', text: value.summary }],
      },
      async execute(args = {}) {
        const report = collectUsageStats({
          dshHome: resolveDshHome(),
          range: normalizeUsageRange(args.range || 'all'),
          project: String(args.project || '').trim(),
          forceRefresh: args.refresh === true,
        })
        return {
          ok: Boolean(report.ok),
          range: report.range,
          sessions: report.overview.sessions,
          messages: report.overview.messages,
          totalTokens: report.overview.totalTokens,
          realConsumedTokens: report.costSummary.realConsumedTokens,
          cacheHitRate: report.overview.cacheHitRate,
          totalCostUsd: report.costSummary.totalCostUsd,
          totalCostCny: report.costSummary.totalCostCny,
          currency: report.costSummary.currency || 'USD',
          requestLogTotal: report.requestLogTotal || 0,
          xiyoujiBooks: report.overview.xiyoujiBooks,
          topModel: report.overview.topModel,
          summary: formatUsageText(report),
        }
      },
    }),
  ]
}
