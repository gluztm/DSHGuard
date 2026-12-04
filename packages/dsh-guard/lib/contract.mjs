import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import {
  appendAuditEntry,
  atomicWriteText,
  detectActiveProfile,
  inspectContextAudit,
  normalizeProfileTarget,
  probeMcpServers,
  readAuditLog,
  resolveDshHome,
} from './governance.mjs';
import {
  executeStorageCleanup,
  inspectLogRadar,
  planStorageCleanup,
  redactLogLine,
} from './hygiene.mjs';
import { inspectModelRouting, toggleModelEntry, tuneProviderRouting } from './routing.mjs';
import { inspectSecurityBaseline } from './baseline.mjs';
import { applyScene, previewSceneApply } from './scenes.mjs';
import {
  PACKAGE_VERSION,
  inspectHealth,
  inspectSnapshots,
  repairBrokenModuleLinks,
  restoreSnapshotConfig,
  togglePatchEntry,
  updateMcpTimeout,
} from './inspector.mjs';

export const CONTRACT_SCHEMA_VERSION = 1;
export const HEALTH_SUMMARY_KIND = 'dsh-guard-health-summary';
export const CHANGE_PLAN_KIND = 'dsh-guard-change-plan';
export const ESCALATION_TICKET_KIND = 'dsh-guard-escalation-ticket';

export const CHANGE_PLAN_OPERATIONS = [
  'scene-apply',
  'toggle-entry',
  'mcp-timeout',
  'routing-toggle-model',
  'routing-tune',
  'snapshot-restore',
  'storage-recycle',
  'repair-links',
];

export const TICKET_CATEGORIES = [
  'process-unlock',
  'cold-package-op',
  'vault-dpapi',
  'runtime-upgrade',
  'host-restart',
];

export const TICKET_PRIORITIES = ['high', 'normal', 'low'];
export const TICKET_STATUSES = ['open', 'acknowledged', 'resolved', 'dismissed'];

const STATE_REL_DIR = 'guard-state';
const HEALTH_SUMMARY_FILE = 'health-summary.json';
const CHANGE_PLANS_FILE = 'change-plans.json';
const TICKETS_FILE = 'tickets.json';
const MAX_PLANS = 50;
const MAX_TICKETS = 100;
const DEFAULT_PLAN_TTL_HOURS = 24;

function getStateFilePath(dshHome, fileName) {
  return path.join(resolveDshHome(dshHome), STATE_REL_DIR, fileName);
}

function escapeRegExp(text) {
  return String(text || '').replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

function sanitizeContractText(dshHome, value, maxLen = 280) {
  let s = String(value ?? '').replace(/[\r\n]+/g, ' ').trim();
  if (!s) return '';
  if (dshHome) {
    const resolved = path.resolve(dshHome);
    const variants = Array.from(
      new Set([resolved, resolved.replace(/\\/g, '/'), resolved.replace(/\//g, '\\')]),
    ).filter(Boolean);
    for (const v of variants) {
      s = s.replace(new RegExp(escapeRegExp(v), 'gi'), '~');
    }
  }
  s = redactLogLine(s);
  if (s.length > maxLen) {
    return `${s.slice(0, maxLen - 1)}…`;
  }
  return s;
}

function readJsonState(filePath, fallback) {
  try {
    if (!fs.existsSync(filePath)) return fallback;
    const raw = fs.readFileSync(filePath, 'utf8');
    const parsed = JSON.parse(raw);
    return parsed && typeof parsed === 'object' ? parsed : fallback;
  } catch {
    return fallback;
  }
}

function makeShortId(prefix) {
  const stamp = new Date()
    .toISOString()
    .replace(/[-:T.Z]/g, '')
    .slice(0, 14);
  return `${prefix}-${stamp}-${crypto.randomBytes(3).toString('hex')}`;
}

function loadRawPlans(dshHome) {
  const filePath = getStateFilePath(dshHome, CHANGE_PLANS_FILE);
  const parsed = readJsonState(filePath, { schemaVersion: CONTRACT_SCHEMA_VERSION, plans: [] });
  return Array.isArray(parsed.plans) ? parsed.plans : [];
}

function saveRawPlans(dshHome, plans) {
  const filePath = getStateFilePath(dshHome, CHANGE_PLANS_FILE);
  const pending = plans.filter((p) => p && p.status === 'pending');
  const others = plans.filter((p) => p && p.status !== 'pending');
  const trimmed = [...pending, ...others].slice(0, MAX_PLANS);
  atomicWriteText(
    filePath,
    `${JSON.stringify({ schemaVersion: CONTRACT_SCHEMA_VERSION, updatedAt: new Date().toISOString(), plans: trimmed }, null, 2)}\n`,
  );
  return trimmed;
}

function expireStalePlans(plans, nowMs = Date.now()) {
  let dirty = false;
  const next = plans.map((p) => {
    if (!p || p.status !== 'pending') return p;
    const expMs = Date.parse(p.expiresAt || '');
    if (Number.isFinite(expMs) && nowMs > expMs) {
      dirty = true;
      return {
        ...p,
        status: 'expired',
        decidedAt: p.decidedAt || new Date(nowMs).toISOString(),
      };
    }
    return p;
  });
  return { plans: next, dirty };
}

function loadRawTickets(dshHome) {
  const filePath = getStateFilePath(dshHome, TICKETS_FILE);
  const parsed = readJsonState(filePath, { schemaVersion: CONTRACT_SCHEMA_VERSION, tickets: [] });
  return Array.isArray(parsed.tickets) ? parsed.tickets : [];
}

function saveRawTickets(dshHome, tickets) {
  const filePath = getStateFilePath(dshHome, TICKETS_FILE);
  const active = tickets.filter((t) => t && (t.status === 'open' || t.status === 'acknowledged'));
  const closed = tickets.filter((t) => t && t.status !== 'open' && t.status !== 'acknowledged');
  const trimmed = [...active, ...closed].slice(0, MAX_TICKETS);
  atomicWriteText(
    filePath,
    `${JSON.stringify({ schemaVersion: CONTRACT_SCHEMA_VERSION, updatedAt: new Date().toISOString(), tickets: trimmed }, null, 2)}\n`,
  );
  return trimmed;
}

/**
 * Build a strictly redacted L0 health summary projection suitable for external coordinator plugins.
 */
export function buildHealthSummaryProjection(dshHome, options = {}) {
  const home = resolveDshHome(dshHome);
  const activeProfile =
    normalizeProfileTarget(options.target || options.activeProfile) ||
    detectActiveProfile({ ctx: options.ctx, dshHome: home });
  const health = options.health || inspectHealth({ dshHome: home, activeProfile, ctx: options.ctx });
  const ctxAudit = options.contextAudit || inspectContextAudit(home, health, activeProfile);
  const routing = options.routing || inspectModelRouting(home, { target: activeProfile, ctx: options.ctx });
  const baseline = options.baseline || inspectSecurityBaseline(home, { target: activeProfile, ctx: options.ctx });
  const radar = options.radar || inspectLogRadar(home, { hours: 24, maxGroups: 5 });
  const auditEntries = readAuditLog(home, 5);
  const activeCtx = (ctxAudit.profiles || []).find((p) => p.profile === activeProfile) || (ctxAudit.profiles || [])[0] || null;
  const prof = (health.profiles && health.profiles[activeProfile]) || health.profile || {};

  const { plans } = expireStalePlans(loadRawPlans(home));
  const pendingPlans = plans.filter((p) => p && p.status === 'pending').length;
  const tickets = loadRawTickets(home);
  const openTickets = tickets.filter((t) => t && (t.status === 'open' || t.status === 'acknowledged')).length;

  let mcpProbeSummary = null;
  if (options.mcpProbe && options.mcpProbe.summary) {
    mcpProbeSummary = {
      totalEnabled: Number(options.mcpProbe.summary.totalEnabled || 0),
      healthy: Number(options.mcpProbe.summary.healthy || 0),
      unhealthy: Number(options.mcpProbe.summary.unhealthy || 0),
    };
  }

  return {
    kind: HEALTH_SUMMARY_KIND,
    schemaVersion: CONTRACT_SCHEMA_VERSION,
    companionVersion: PACKAGE_VERSION,
    generatedAt: new Date().toISOString(),
    platform: process.platform,
    activeProfile,
    healthy: Boolean(health.healthy),
    issues: Array.isArray(health.issues)
      ? health.issues.slice(0, 15).map((msg) => sanitizeContractText(home, msg, 180))
      : [],
    profile: {
      exists: Boolean(prof.exists),
      thirdPartyCount: Number(prof.thirdPartyCount || 0),
      mcpCount: Number(prof.mcpCount || 0),
      disabledEntryCount: Number(prof.disabledEntryCount || 0),
      brokenLinkCount: Number(prof.brokenLinkCount || 0),
    },
    context: activeCtx
      ? {
          level: activeCtx.level || 'light',
          estimatedBaseTokens: Number(activeCtx.estimatedBaseTokens || 0),
          enabledPlugins: Number(activeCtx.enabledPlugins || 0),
          enabledMcps: Number(activeCtx.enabledMcps || 0),
          modelVisibleSkills: Number(activeCtx.modelVisibleSkills || 0),
        }
      : null,
    routing: {
      providerCount: Number(routing.summary?.providerCount || 0),
      activeModels: Number(routing.summary?.activeModels || 0),
      totalModels: Number(routing.summary?.totalModels || 0),
      errorCount: Number(routing.summary?.errorCount || 0),
      warnCount: Number(routing.summary?.warnCount || 0),
      orphanCredentialCount: Number(routing.summary?.orphanCredentialCount || 0),
    },
    baseline: {
      posture: String(baseline.posture || 'balanced'),
      highCount: Number(baseline.counts?.high || 0),
      warnCount: Number(baseline.counts?.warn || 0),
      passCount: Number(baseline.counts?.pass || 0),
    },
    mcpProbe: mcpProbeSummary,
    logRadar24h: {
      errorCount: Number(radar.errorCount || 0),
      warnCount: Number(radar.warnCount || 0),
      uniqueCount: Number(radar.uniqueCount || 0),
    },
    recentAudit: {
      lastTimestamp: auditEntries[0]?.ts || null,
      lastAction: auditEntries[0]?.action || null,
      recentCount: auditEntries.length,
    },
    contract: {
      pendingPlans,
      openTickets,
    },
  };
}

/**
 * Write the redacted health summary projection atomically to `~/.dsh/guard-state/health-summary.json`.
 */
export function writeHealthSummaryProjection(dshHome, options = {}) {
  const home = resolveDshHome(dshHome);
  const summary = buildHealthSummaryProjection(home, options);
  const filePath = getStateFilePath(home, HEALTH_SUMMARY_FILE);
  atomicWriteText(filePath, `${JSON.stringify(summary, null, 2)}\n`);
  return {
    ok: true,
    relPath: `${STATE_REL_DIR}/${HEALTH_SUMMARY_FILE}`,
    summary,
  };
}

/**
 * Read the last persisted health summary projection if present and valid.
 */
export function readHealthSummaryProjection(dshHome) {
  const home = resolveDshHome(dshHome);
  const filePath = getStateFilePath(home, HEALTH_SUMMARY_FILE);
  if (!fs.existsSync(filePath)) {
    return {
      ok: false,
      exists: false,
      relPath: `${STATE_REL_DIR}/${HEALTH_SUMMARY_FILE}`,
      error: 'health-summary.json 尚未生成',
    };
  }
  const parsed = readJsonState(filePath, null);
  if (!parsed || parsed.kind !== HEALTH_SUMMARY_KIND) {
    return {
      ok: false,
      exists: true,
      relPath: `${STATE_REL_DIR}/${HEALTH_SUMMARY_FILE}`,
      error: 'health-summary.json 格式无效',
    };
  }
  return {
    ok: true,
    exists: true,
    relPath: `${STATE_REL_DIR}/${HEALTH_SUMMARY_FILE}`,
    summary: parsed,
  };
}

function previewPlanOperation(home, operation, target, params, options = {}) {
  const guard = options.guard || null;
  if (operation === 'scene-apply') {
    const sceneId = String(params.sceneId || '').trim();
    if (!sceneId) return { ok: false, error: 'scene-apply 缺少 sceneId' };
    const pre = previewSceneApply(home, sceneId, { target, ctx: options.ctx, guard });
    if (!pre.ok) return pre;
    const diffPreview = [
      ...(pre.pluginChanges || []).map((c) => `plugin ${c.name}: ${c.currentEnabled ? 'on' : 'off'} -> ${c.targetEnabled ? 'on' : 'off'}`),
      ...(pre.mcpChanges || []).map((c) => `mcp ${c.serverName}: ${c.currentEnabled ? 'on' : 'off'} -> ${c.targetEnabled ? 'on' : 'off'}`),
      ...(pre.skillChanges || []).map((c) => `skill ${c.name}: ${c.currentModelVisible ? 'on' : 'off'} -> ${c.targetModelVisible ? 'on' : 'off'}`),
    ].slice(0, 12);
    return {
      ok: true,
      tier: 'L2',
      requiresRestart: true,
      estimatedChanges: Number(pre.totalChanges || 0),
      summary: `应用工作场景「${pre.scene.name}」(${target}) · 预计变更 ${pre.totalChanges} 项`,
      diffPreview,
      normalizedParams: { sceneId },
    };
  }

  if (operation === 'toggle-entry') {
    const id = String(params.id || '').trim();
    if (!id) return { ok: false, error: 'toggle-entry 缺少 id' };
    const health = inspectHealth({ dshHome: home, activeProfile: target, ctx: options.ctx, guard });
    const ext = (health.extensions && health.extensions[target]) || { plugins: [], mcpServers: [] };
    const pluginMatch = (ext.plugins || []).find((p) => p.primaryId === id || (p.loaderIds || []).includes(id) || p.name === id);
    const mcpMatch = (ext.mcpServers || []).find((m) => m.id === id || m.serverName === id);
    if (!pluginMatch && !mcpMatch) {
      return { ok: false, error: `在 ${target} 中未找到扩展或 MCP 条目 ${id}` };
    }
    if (pluginMatch && (!pluginMatch.canToggle || pluginMatch.isCore)) {
      return { ok: false, error: `核心或自身组件 ${pluginMatch.name} 受保护，不能通过变更单禁用` };
    }
    const targetId = pluginMatch ? pluginMatch.primaryId : mcpMatch.id;
    const currentEnabled = pluginMatch ? Boolean(pluginMatch.enabled) : Boolean(mcpMatch.enabled);
    const wantDisabled = typeof params.disabled === 'boolean' ? params.disabled : currentEnabled;
    const willChange = currentEnabled === wantDisabled;
    const label = pluginMatch ? pluginMatch.name : mcpMatch.serverName;
    return {
      ok: true,
      tier: 'L2',
      requiresRestart: true,
      estimatedChanges: willChange ? 1 : 0,
      summary: `${wantDisabled ? '禁用' : '启用'} ${label} (${target})`,
      diffPreview: [`${targetId}: ${currentEnabled ? 'enabled' : 'disabled'} -> ${wantDisabled ? 'disabled' : 'enabled'}`],
      normalizedParams: { id: targetId, disabled: wantDisabled },
    };
  }

  if (operation === 'mcp-timeout') {
    const id = String(params.id || '').trim();
    const timeoutMs = Math.round(Number(params.timeoutMs));
    if (!id) return { ok: false, error: 'mcp-timeout 缺少 id' };
    if (!Number.isFinite(timeoutMs) || timeoutMs < 5000 || timeoutMs > 600000) {
      return { ok: false, error: 'timeoutMs 须在 5000 到 600000 ms 之间' };
    }
    const health = inspectHealth({ dshHome: home, activeProfile: target, ctx: options.ctx, guard });
    const ext = (health.extensions && health.extensions[target]) || { mcpServers: [] };
    const mcp = (ext.mcpServers || []).find((m) => m.id === id);
    if (!mcp) return { ok: false, error: `在 ${target} 中未找到 MCP 服务 ${id}` };
    const curMs = Number(mcp.toolCallTimeoutMs || 60000);
    return {
      ok: true,
      tier: 'L2',
      requiresRestart: true,
      estimatedChanges: curMs === timeoutMs ? 0 : 1,
      summary: `调整 MCP ${mcp.serverName} 超时为 ${timeoutMs}ms (${target})`,
      diffPreview: [`${mcp.serverName} (${mcp.id}): ${curMs}ms -> ${timeoutMs}ms`],
      normalizedParams: { id: mcp.id, timeoutMs },
    };
  }

  if (operation === 'routing-toggle-model') {
    const providerId = String(params.providerId || '').trim();
    const modelId = String(params.modelId || '').trim();
    if (!providerId || !modelId) return { ok: false, error: 'routing-toggle-model 缺少 providerId 或 modelId' };
    const disabled = params.disabled !== false;
    const pre = toggleModelEntry(home, {
      target,
      providerId,
      modelId,
      disabled,
      dryRun: true,
      ctx: options.ctx,
    });
    if (!pre.ok) return pre;
    return {
      ok: true,
      tier: 'L2',
      requiresRestart: true,
      estimatedChanges: pre.changed ? 1 : 0,
      summary: `${disabled ? '停用' : '启用'}模型 ${providerId}/${modelId} (${target})`,
      diffPreview: [`${providerId}/${modelId}: ${disabled ? 'active -> disabled' : 'disabled -> active'}`],
      normalizedParams: { providerId, modelId, disabled },
    };
  }

  if (operation === 'routing-tune') {
    const providerId = String(params.providerId || '').trim();
    if (!providerId) return { ok: false, error: 'routing-tune 缺少 providerId' };
    const pre = tuneProviderRouting(home, {
      target,
      providerId,
      reasoning: params.reasoning,
      cacheRetention: params.cacheRetention,
      dryRun: true,
      ctx: options.ctx,
    });
    if (!pre.ok) return pre;
    return {
      ok: true,
      tier: 'L2',
      requiresRestart: true,
      estimatedChanges: pre.changed ? 1 : 0,
      summary: `微调提供商 ${providerId} 路由参数 (${target})`,
      diffPreview: [
        params.reasoning !== undefined ? `reasoning -> ${params.reasoning || 'default'}` : null,
        params.cacheRetention !== undefined ? `cacheRetention -> ${params.cacheRetention || 'default'}` : null,
      ].filter(Boolean),
      normalizedParams: {
        providerId,
        ...(params.reasoning !== undefined ? { reasoning: params.reasoning } : {}),
        ...(params.cacheRetention !== undefined ? { cacheRetention: params.cacheRetention } : {}),
      },
    };
  }

  if (operation === 'snapshot-restore') {
    const snapshotId = String(params.snapshotId || '').trim();
    if (!snapshotId || /[\\/]|\.\./.test(snapshotId)) {
      return { ok: false, error: 'snapshot-restore 缺少合法 snapshotId' };
    }
    const listed = inspectSnapshots({ dshHome: home, guard, limit: 50 });
    const snap = (listed.snapshots || []).find((s) => s.id === snapshotId);
    if (!snap) return { ok: false, error: `未找到快照 ${snapshotId}` };
    if (!snap.restorableCount) {
      return { ok: false, error: '该快照不包含伴生插件可还原的配置文件' };
    }
    return {
      ok: true,
      tier: 'L2',
      requiresRestart: true,
      estimatedChanges: Number(snap.changedCount || snap.restorableCount || 1),
      summary: `还原快照 ${snapshotId}（${snap.restorableCount} 个配置文件，执行前自动备份）`,
      diffPreview: (snap.files || [])
        .filter((f) => f.restorableInPlugin)
        .slice(0, 8)
        .map((f) => `${f.relPath} (${f.status || 'unknown'})`),
      normalizedParams: { snapshotId },
    };
  }

  if (operation === 'storage-recycle') {
    const buckets = Array.isArray(params.buckets) ? params.buckets : undefined;
    const minAgeDays = Number.isFinite(Number(params.minAgeDays)) ? Number(params.minAgeDays) : 0;
    const plan = planStorageCleanup(home, { buckets, minAgeDays });
    if (!plan.ok) return plan;
    return {
      ok: true,
      tier: 'L1',
      requiresRestart: false,
      estimatedChanges: Number(plan.itemCount || 0),
      summary: `可逆回收 ${plan.itemCount} 个文件 (${plan.humanTotalSize}) 到 guard-recycle`,
      diffPreview: (plan.items || []).slice(0, 8).map((it) => `[${it.bucket}] ${it.relPath} (${it.size} B)`),
      normalizedParams: { buckets: plan.buckets, minAgeDays: plan.minAgeDays },
    };
  }

  if (operation === 'repair-links') {
    const health = inspectHealth({ dshHome: home, activeProfile: target, ctx: options.ctx, guard });
    const prof = (health.profiles && health.profiles[target]) || health.profile || {};
    const broken = Array.isArray(prof.brokenLinks) ? prof.brokenLinks : [];
    return {
      ok: true,
      tier: 'L1',
      requiresRestart: false,
      estimatedChanges: broken.length,
      summary:
        broken.length > 0
          ? `修复 ${target} 档案中的 ${broken.length} 处断裂依赖软链接`
          : `${target} 当前无断裂依赖软链接`,
      diffPreview: broken.slice(0, 8).map((b) => `${b.name} (${b.reason || 'broken'})`),
      normalizedParams: {},
    };
  }

  return { ok: false, error: `不支持的变更操作类型: ${operation}` };
}

/**
 * Create a standardized L1/L2 change plan (Dry-Run only; never mutates target configs until approved).
 */
export function createChangePlan(dshHome, input = {}, options = {}) {
  const home = resolveDshHome(dshHome);
  const operation = String(input.operation || '').trim().toLowerCase();
  if (!CHANGE_PLAN_OPERATIONS.includes(operation)) {
    return { ok: false, error: `未知操作类型，允许值: ${CHANGE_PLAN_OPERATIONS.join(', ')}` };
  }

  const target =
    normalizeProfileTarget(input.target) || detectActiveProfile({ ctx: options.ctx, dshHome: home });
  const params = input.params && typeof input.params === 'object' && !Array.isArray(input.params)
    ? input.params
    : {};

  const preview = previewPlanOperation(home, operation, target, params, options);
  if (!preview.ok) return preview;

  const ttlRaw = Number(input.ttlHours);
  const ttlHours = Number.isFinite(ttlRaw) ? Math.max(1, Math.min(168, ttlRaw)) : DEFAULT_PLAN_TTL_HOURS;
  const now = Date.now();
  const plan = {
    kind: CHANGE_PLAN_KIND,
    schemaVersion: CONTRACT_SCHEMA_VERSION,
    planId: makeShortId('plan'),
    tier: preview.tier,
    status: 'pending',
    operation,
    target,
    requestedBy: sanitizeContractText(home, input.requestedBy || 'companion-ui', 64) || 'companion-ui',
    reason: sanitizeContractText(home, input.reason || '', 180),
    params: preview.normalizedParams,
    summary: sanitizeContractText(home, preview.summary, 200),
    diffPreview: preview.diffPreview.map((line) => sanitizeContractText(home, line, 160)),
    estimatedChanges: preview.estimatedChanges,
    requiresRestart: Boolean(preview.requiresRestart),
    createdAt: new Date(now).toISOString(),
    expiresAt: new Date(now + ttlHours * 3600 * 1000).toISOString(),
    decidedAt: null,
    approvedBy: null,
    rollbackSnapshotId: null,
    executionMessage: null,
  };

  const { plans: existing } = expireStalePlans(loadRawPlans(home), now);
  saveRawPlans(home, [plan, ...existing]);

  appendAuditEntry(home, {
    action: 'plan.create',
    target,
    summary: `生成 ${plan.tier} 变更单 ${plan.planId} (${plan.operation}): ${plan.summary}`,
    ok: true,
  });

  return { ok: true, plan };
}

/**
 * List standardized change plans with automatic expiry check.
 */
export function listChangePlans(dshHome, options = {}) {
  const home = resolveDshHome(dshHome);
  const { plans: checked, dirty } = expireStalePlans(loadRawPlans(home));
  const persisted = dirty ? saveRawPlans(home, checked) : checked;

  const statusFilter = options.status ? String(options.status).trim().toLowerCase() : '';
  const limit = Number.isFinite(Number(options.limit)) ? Math.max(1, Math.min(100, Number(options.limit))) : 30;
  const filtered = statusFilter ? persisted.filter((p) => p && p.status === statusFilter) : persisted;

  const counts = { total: persisted.length, pending: 0, executed: 0, cancelled: 0, expired: 0, failed: 0 };
  for (const p of persisted) {
    if (p && Object.prototype.hasOwnProperty.call(counts, p.status)) {
      counts[p.status] += 1;
    }
  }

  return {
    ok: true,
    counts,
    plans: filtered.slice(0, limit),
  };
}

/**
 * Approve and execute a pending standardized change plan atomically.
 */
export function approveAndExecuteChangePlan(dshHome, planId, options = {}) {
  const home = resolveDshHome(dshHome);
  const id = String(planId || '').trim();
  if (!id) return { ok: false, error: '缺少变更单 planId' };

  const now = Date.now();
  const { plans } = expireStalePlans(loadRawPlans(home), now);
  const idx = plans.findIndex((p) => p && p.planId === id);
  if (idx === -1) {
    return { ok: false, error: `未找到变更单 ${id}` };
  }

  const plan = plans[idx];
  if (plan.status !== 'pending') {
    return { ok: false, error: `变更单 ${id} 当前状态为 ${plan.status}，无法重复审批执行` };
  }

  const guard = options.guard || null;
  const params = plan.params || {};
  let execRes;
  if (plan.operation === 'scene-apply') {
    execRes = applyScene(home, params.sceneId, { target: plan.target, ctx: options.ctx, guard });
  } else if (plan.operation === 'toggle-entry') {
    execRes = togglePatchEntry(home, plan.target, params.id, Boolean(params.disabled), guard);
  } else if (plan.operation === 'mcp-timeout') {
    execRes = updateMcpTimeout(home, plan.target, params.id, params.timeoutMs, guard);
  } else if (plan.operation === 'routing-toggle-model') {
    execRes = toggleModelEntry(home, {
      target: plan.target,
      providerId: params.providerId,
      modelId: params.modelId,
      disabled: Boolean(params.disabled),
      ctx: options.ctx,
    });
  } else if (plan.operation === 'routing-tune') {
    execRes = tuneProviderRouting(home, {
      target: plan.target,
      providerId: params.providerId,
      reasoning: params.reasoning,
      cacheRetention: params.cacheRetention,
      ctx: options.ctx,
    });
  } else if (plan.operation === 'snapshot-restore') {
    execRes = restoreSnapshotConfig(home, guard, params.snapshotId);
  } else if (plan.operation === 'storage-recycle') {
    execRes = executeStorageCleanup(home, {
      buckets: params.buckets,
      minAgeDays: params.minAgeDays,
    });
  } else if (plan.operation === 'repair-links') {
    execRes = repairBrokenModuleLinks(home, plan.target);
  } else {
    execRes = { ok: false, error: `不支持的操作 ${plan.operation}` };
  }

  const rollbackSnapshotId =
    execRes && (execRes.snapshotId || execRes.preRestoreId || execRes.batchId)
      ? String(execRes.snapshotId || execRes.preRestoreId || execRes.batchId)
      : null;

  const execMsg = execRes && execRes.ok
    ? (execRes.restartHint || execRes.message || (execRes.restoredFiles ? `已恢复 ${execRes.restoredFiles.length} 个文件` : '执行成功'))
    : (execRes && execRes.error ? execRes.error : '执行失败');

  const updated = {
    ...plan,
    status: execRes && execRes.ok ? 'executed' : 'failed',
    decidedAt: new Date(now).toISOString(),
    approvedBy: sanitizeContractText(home, options.approvedBy || 'user', 64) || 'user',
    rollbackSnapshotId,
    executionMessage: sanitizeContractText(home, execMsg, 220),
  };

  plans[idx] = updated;
  saveRawPlans(home, plans);

  appendAuditEntry(home, {
    action: 'plan.execute',
    target: plan.target,
    summary: `审批执行变更单 ${id} (${plan.operation}): ${updated.executionMessage}`,
    snapshotId: rollbackSnapshotId || '',
    ok: Boolean(execRes && execRes.ok),
  });

  if (execRes && execRes.ok) {
    try {
      writeHealthSummaryProjection(home, { target: plan.target, ctx: options.ctx, guard });
    } catch {
      // Best-effort projection refresh.
    }
  }

  return {
    ok: Boolean(execRes && execRes.ok),
    plan: updated,
    rollbackSnapshotId,
    message: updated.executionMessage,
    ...(execRes && execRes.ok ? {} : { error: updated.executionMessage }),
  };
}

/**
 * Cancel a pending change plan without mutating target configuration.
 */
export function cancelChangePlan(dshHome, planId, options = {}) {
  const home = resolveDshHome(dshHome);
  const id = String(planId || '').trim();
  if (!id) return { ok: false, error: '缺少变更单 planId' };

  const now = Date.now();
  const { plans } = expireStalePlans(loadRawPlans(home), now);
  const idx = plans.findIndex((p) => p && p.planId === id);
  if (idx === -1) return { ok: false, error: `未找到变更单 ${id}` };
  if (plans[idx].status !== 'pending') {
    return { ok: false, error: `变更单 ${id} 状态为 ${plans[idx].status}，无法取消` };
  }

  const updated = {
    ...plans[idx],
    status: 'cancelled',
    decidedAt: new Date(now).toISOString(),
    approvedBy: sanitizeContractText(home, options.cancelledBy || 'user', 64) || 'user',
    executionMessage: sanitizeContractText(home, options.reason || '已取消变更单', 160),
  };
  plans[idx] = updated;
  saveRawPlans(home, plans);

  appendAuditEntry(home, {
    action: 'plan.cancel',
    target: updated.target,
    summary: `取消变更单 ${id} (${updated.operation})`,
    ok: true,
  });

  return { ok: true, plan: updated };
}

/**
 * Derive out-of-band escalation ticket suggestions purely via L0 read-only checks.
 */
export function suggestEscalationTickets(dshHome, options = {}) {
  const home = resolveDshHome(dshHome);
  const activeProfile =
    normalizeProfileTarget(options.target || options.activeProfile) ||
    detectActiveProfile({ ctx: options.ctx, dshHome: home });
  const health = options.health || inspectHealth({ dshHome: home, activeProfile, ctx: options.ctx });
  const baseline = options.baseline || inspectSecurityBaseline(home, { target: activeProfile, ctx: options.ctx });
  const radar = options.radar || inspectLogRadar(home, { hours: 48, maxGroups: 10 });
  const prof = (health.profiles && health.profiles[activeProfile]) || health.profile || {};
  const suggestions = [];

  if ((prof.brokenLinkCount || 0) > 0 || (Array.isArray(prof.missingBundles) && prof.missingBundles.length > 0)) {
    const names = [
      ...((prof.brokenLinks || []).map((b) => b.name)),
      ...((prof.missingBundles || []).map((m) => (typeof m === 'string' ? m : m.name))),
    ]
      .filter(Boolean)
      .slice(0, 4);
    suggestions.push({
      category: 'cold-package-op',
      priority: 'high',
      target: activeProfile,
      title: `需要冷重装或补全 ${activeProfile} 依赖包 (${names.join(', ') || 'node_modules'})`,
      detail: `伴生插件检测到 ${prof.brokenLinkCount || 0} 处断链与 ${(prof.missingBundles || []).length} 项缺失包，如无法本地链接自愈，需在宿主停机态执行 npm 安装。`,
      suggestedAction: '关闭 DSH 宿主后在桌面端或终端执行依赖修复/冷安装。',
    });
  }

  const baseChecks = Array.isArray(baseline.checks) ? baseline.checks : [];
  const credRisk = baseChecks.find(
    (c) => c.code === 'inline_provider_apikey' || c.code === 'creds_loose_mode',
  );
  if (credRisk) {
    suggestions.push({
      category: 'vault-dpapi',
      priority: credRisk.severity === 'high' ? 'high' : 'normal',
      target: activeProfile,
      title:
        credRisk.code === 'inline_provider_apikey'
          ? '将内联明文 apiKey 迁移至加密保险箱'
          : '收紧 .credentials.yaml 凭据文件权限或导入 DPAPI 保险箱',
      detail: sanitizeContractText(home, credRisk.message, 220),
      suggestedAction:
        process.platform === 'win32'
          ? '可在原生 DSH 守护壳的 DPAPI 保险箱或模型页签盲写完成迁移。'
          : '在模型页签通过 apiKeyEnv 盲写替换内联明文，并将 .credentials.yaml 权限收紧为 0600。',
    });
  }

  const lockSig = (radar.signatures || []).find((sig) => /EBUSY|EPERM|locked|占用/i.test(sig.sample || ''));
  if (lockSig) {
    suggestions.push({
      category: 'process-unlock',
      priority: 'high',
      target: activeProfile,
      title: '检测到文件锁或权限占用报错，需带外解锁进程',
      detail: sanitizeContractText(home, lockSig.sample, 220),
      suggestedAction:
        process.platform === 'win32'
          ? '使用原生 DSH 守护壳执行文件锁扫描与残留 Node 进程清理。'
          : '检查并结束占用目标目录的残留 Node/DSH 进程后重试。',
    });
  }

  const plans = loadRawPlans(home);
  const fifteenMinAgo = Date.now() - 15 * 60 * 1000;
  const recentRestartPlan = plans.find(
    (p) =>
      p &&
      p.status === 'executed' &&
      p.requiresRestart &&
      Date.parse(p.decidedAt || '') >= fifteenMinAgo,
  );
  if (recentRestartPlan) {
    suggestions.push({
      category: 'host-restart',
      priority: 'normal',
      target: recentRestartPlan.target || activeProfile,
      title: `已执行 ${recentRestartPlan.operation} 变更，建议重启 DSH 宿主使新配置生效`,
      detail: sanitizeContractText(home, recentRestartPlan.summary, 220),
      suggestedAction: '通过原生桌面端「安全重启」或手动重启 DSH 宿主进程。',
    });
  }

  return {
    ok: true,
    target: activeProfile,
    suggestions,
  };
}

/**
 * Create a sanitized out-of-band escalation ticket for the user or native desktop app.
 */
export function createEscalationTicket(dshHome, input = {}, options = {}) {
  const home = resolveDshHome(dshHome);
  const category = String(input.category || '').trim().toLowerCase();
  if (!TICKET_CATEGORIES.includes(category)) {
    return { ok: false, error: `未知工单类别，允许值: ${TICKET_CATEGORIES.join(', ')}` };
  }

  const rawPriority = String(input.priority || 'normal').trim().toLowerCase();
  const priority = TICKET_PRIORITIES.includes(rawPriority) ? rawPriority : 'normal';
  const target =
    input.target === 'all'
      ? 'all'
      : normalizeProfileTarget(input.target) || detectActiveProfile({ ctx: options.ctx, dshHome: home });

  const title = sanitizeContractText(home, input.title || '', 140);
  if (!title) return { ok: false, error: '工单标题不能为空' };
  const detail = sanitizeContractText(home, input.detail || '', 320);
  const suggestedAction = sanitizeContractText(home, input.suggestedAction || '', 240);
  const requestedBy = sanitizeContractText(home, input.requestedBy || 'companion-ui', 64) || 'companion-ui';

  const tickets = loadRawTickets(home);
  if (input.allowDuplicate !== true) {
    const existing = tickets.find(
      (t) =>
        t &&
        (t.status === 'open' || t.status === 'acknowledged') &&
        t.category === category &&
        t.target === target &&
        t.title === title,
    );
    if (existing) {
      return { ok: true, deduplicated: true, ticket: existing };
    }
  }

  const nowIso = new Date().toISOString();
  const ticket = {
    kind: ESCALATION_TICKET_KIND,
    schemaVersion: CONTRACT_SCHEMA_VERSION,
    ticketId: makeShortId('tkt'),
    category,
    priority,
    status: 'open',
    target,
    title,
    detail,
    suggestedAction,
    requestedBy,
    createdAt: nowIso,
    updatedAt: nowIso,
    resolutionNote: '',
  };

  saveRawTickets(home, [ticket, ...tickets]);
  appendAuditEntry(home, {
    action: 'ticket.create',
    target,
    summary: `新建带外工单 ${ticket.ticketId} [${category}/${priority}]: ${title}`,
    ok: true,
  });

  return { ok: true, deduplicated: false, ticket };
}

/**
 * List escalation tickets sorted with open/acknowledged first.
 */
export function listEscalationTickets(dshHome, options = {}) {
  const home = resolveDshHome(dshHome);
  const tickets = loadRawTickets(home);
  const statusFilter = options.status ? String(options.status).trim().toLowerCase() : '';
  const limit = Number.isFinite(Number(options.limit)) ? Math.max(1, Math.min(100, Number(options.limit))) : 40;

  const counts = { total: tickets.length, open: 0, acknowledged: 0, resolved: 0, dismissed: 0 };
  for (const t of tickets) {
    if (t && Object.prototype.hasOwnProperty.call(counts, t.status)) {
      counts[t.status] += 1;
    }
  }

  const rank = (st) => (st === 'open' ? 0 : st === 'acknowledged' ? 1 : 2);
  const sorted = [...tickets]
    .filter((t) => (!statusFilter ? true : t && t.status === statusFilter))
    .sort((a, b) => {
      const rDiff = rank(a.status) - rank(b.status);
      if (rDiff !== 0) return rDiff;
      return String(b.updatedAt || b.createdAt || '').localeCompare(String(a.updatedAt || a.createdAt || ''));
    });

  return {
    ok: true,
    counts,
    tickets: sorted.slice(0, limit),
  };
}

/**
 * Update an escalation ticket status and redacted resolution note.
 */
export function updateEscalationTicket(dshHome, ticketId, patch = {}) {
  const home = resolveDshHome(dshHome);
  const id = String(ticketId || '').trim();
  if (!id) return { ok: false, error: '缺少工单 ticketId' };

  const status = String(patch.status || '').trim().toLowerCase();
  if (!TICKET_STATUSES.includes(status)) {
    return { ok: false, error: `无效的工单状态，允许值: ${TICKET_STATUSES.join(', ')}` };
  }

  const tickets = loadRawTickets(home);
  const idx = tickets.findIndex((t) => t && t.ticketId === id);
  if (idx === -1) return { ok: false, error: `未找到工单 ${id}` };

  const resolutionNote =
    patch.resolutionNote !== undefined
      ? sanitizeContractText(home, patch.resolutionNote, 240)
      : tickets[idx].resolutionNote || '';

  const updated = {
    ...tickets[idx],
    status,
    resolutionNote,
    updatedAt: new Date().toISOString(),
  };
  tickets[idx] = updated;
  saveRawTickets(home, tickets);

  appendAuditEntry(home, {
    action: 'ticket.update',
    target: updated.target,
    summary: `更新工单 ${id} 状态 -> ${status}`,
    ok: true,
  });

  return { ok: true, ticket: updated };
}

export function formatHealthSummaryText(projection) {
  const s = projection && projection.summary ? projection.summary : projection;
  if (!s) return '暂无态势投影数据';
  const lines = [
    `[DSH Guard 态势投影] ${s.activeProfile} · ${s.healthy ? '健康' : `发现 ${s.issues.length} 项异常`} (${s.generatedAt})`,
    `- 扩展与依赖: 第三方 ${s.profile?.thirdPartyCount || 0} · MCP ${s.profile?.mcpCount || 0} · 断链 ${s.profile?.brokenLinkCount || 0}`,
    `- 上下文负荷: ${s.context?.level || 'light'} (~${s.context?.estimatedBaseTokens || 0} tokens) · 可见技能 ${s.context?.modelVisibleSkills || 0}`,
    `- 模型路由与基线: 提供商 ${s.routing?.providerCount || 0} · 活跃模型 ${s.routing?.activeModels || 0}/${s.routing?.totalModels || 0} · 安全态势 ${s.baseline?.posture || 'balanced'}`,
    `- 协同状态: 待审变更单 ${s.contract?.pendingPlans || 0} · 未结带外工单 ${s.contract?.openTickets || 0}`,
  ];
  return lines.join('\n');
}

export function formatChangePlansText(report) {
  const plans = (report && report.plans) || [];
  if (plans.length === 0) return '[DSH Guard 变更单] 暂无记录';
  const lines = [
    `[DSH Guard 变更单] 共 ${report.counts?.total || plans.length} 条 (待审 ${report.counts?.pending || 0})`,
    ...plans.slice(0, 10).map(
      (p) => `- [${p.status}] ${p.planId} (${p.tier}/${p.operation}/${p.target}): ${p.summary}`,
    ),
  ];
  return lines.join('\n');
}

export function formatTicketsText(report) {
  const tickets = (report && report.tickets) || [];
  if (tickets.length === 0) return '[DSH Guard 带外工单] 暂无记录';
  const lines = [
    `[DSH Guard 带外工单] 共 ${report.counts?.total || tickets.length} 条 (未结 ${(report.counts?.open || 0) + (report.counts?.acknowledged || 0)})`,
    ...tickets.slice(0, 10).map(
      (t) => `- [${t.status}/${t.priority}] ${t.ticketId} (${t.category}/${t.target}): ${t.title}`,
    ),
  ];
  return lines.join('\n');
}
