import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {
  appendAuditEntry,
  atomicWriteText,
  detectActiveProfile,
  discoverProfiles,
  inspectSkills,
  normalizeProfileTarget,
  toggleSkillVisibility,
} from './governance.mjs';
import {
  collectPatchNodes,
  createSnapshot,
  inspectCredentialKeysMasked,
  inspectExtensions,
  parseYamlStructure,
  quoteYamlId,
} from './inspector.mjs';
import {
  inspectModelRouting,
  sanitizeUrlForDisplay,
} from './routing.mjs';

export const BLUEPRINT_SCHEMA_VERSION = 1;
export const BLUEPRINT_KIND = 'dsh-guard-sanitized-blueprint';
export const BLUEPRINT_SECTIONS = Object.freeze(['providers', 'mcp-servers', 'permissions', 'skills']);

const SAFE_IDENTIFIER_RE = /^[A-Za-z0-9._/@:+-]{1,120}$/;
const SAFE_ENV_KEY_RE = /^[A-Za-z_][A-Za-z0-9_]{0,127}$/;
const SECRET_LITERAL_RE = /(?:\bsk-[a-zA-Z0-9_-]{12,}\b|Bearer\s+[A-Za-z0-9._~+/=-]{10,}|-----BEGIN\s+[A-Z ]*PRIVATE KEY-----)/i;
const SENSITIVE_PROP_RE = /(?:api[-_]?key|secret|token|password|passwd|authorization)/i;
const BRIDGE_NODE_RE = /(?:^@deepseek-ai\/dsh-webhook|webhook|relay|tunnel|remote-web-ui)/i;
const MAX_BLUEPRINT_PROVIDERS = 50;
const MAX_BLUEPRINT_MCPS = 100;
const MAX_BLUEPRINT_SKILLS = 200;

function safeReadText(filePath) {
  try {
    return fs.existsSync(filePath) ? fs.readFileSync(filePath, 'utf8') : null;
  } catch {
    return null;
  }
}

function safeReadJson(filePath) {
  const raw = safeReadText(filePath);
  if (!raw) return null;
  try {
    return JSON.parse(raw);
  } catch {
    return null;
  }
}

function isLoopbackHostOrUrl(raw) {
  const str = String(raw || '').trim();
  if (!str) return true;
  if (/^(?:127\.0\.0\.1|localhost|::1|\[::1\])(?::\d+)?$/i.test(str)) return true;
  try {
    const u = new URL(str);
    const h = String(u.hostname || '').toLowerCase();
    return h === '127.0.0.1' || h === 'localhost' || h === '::1' || h === '[::1]';
  } catch {
    return false;
  }
}

function sanitizeLocalPathRef(raw) {
  const s = String(raw || '').trim();
  if (!s) return s;
  if (/^(?:[A-Za-z]:[\\/]|\\\\|\/Users\/|\/home\/|~\/)/i.test(s)) {
    const base = path.basename(s.replace(/\\/g, '/')) || 'item';
    return `<LOCAL_PATH>/${base}`;
  }
  return s;
}

function sanitizeMcpCommandAndArgs(command, args) {
  const cleanCmd = sanitizeLocalPathRef(command);
  const cleanArgs = Array.isArray(args)
    ? args.map((a) => sanitizeLocalPathRef(String(a ?? '')))
    : [];
  const hasPlaceholder =
    String(cleanCmd || '').includes('<LOCAL_PATH>') ||
    cleanArgs.some((a) => a.includes('<LOCAL_PATH>'));
  return { command: cleanCmd, args: cleanArgs, hasPlaceholder };
}

function sanitizeBlueprintOutputText(text) {
  const home = os.homedir();
  let out = String(text || '');
  if (home) {
    const escapedHome = home.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    out = out.replace(new RegExp(escapedHome, 'gi'), '<HOME>');
    const posixHome = home.replace(/\\/g, '/').replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    out = out.replace(new RegExp(posixHome, 'gi'), '<HOME>');
  }
  return out;
}

function formatBlueprintYamlScalar(val) {
  if (val === null) return 'null';
  if (typeof val === 'boolean' || typeof val === 'number') return String(val);
  const s = String(val).replace(/[\r\n]/g, ' ');
  return quoteYamlId(s);
}

function classifyDependencySpec(spec) {
  const s = String(spec || '').trim();
  if (s.startsWith('link:')) return 'link';
  if (s.startsWith('file:')) return 'file';
  if (s.startsWith('git+') || s.startsWith('github:') || s.startsWith('gitlab:')) return 'git';
  if (s.startsWith('http://') || s.startsWith('https://')) return 'url';
  return 'registry';
}

function auditSingleProfileBaseline(dshHome, profileName, ctx) {
  const profileDir = path.join(dshHome, 'profiles', profileName);
  const pkg = safeReadJson(path.join(profileDir, 'package.json'));
  const patchText = safeReadText(path.join(profileDir, 'cordis.patch.yml'));
  const baseText = safeReadText(path.join(profileDir, 'cordis.yml'));
  const parsed = parseYamlStructure(patchText !== null ? patchText : (baseText || ''));
  const nodes = collectPatchNodes(parsed);

  const checks = [];
  const addCheck = (category, severity, code, message, suggestion = '') => {
    checks.push({ profile: profileName, category, severity, code, message, suggestion });
  };

  // 1. Permissions & sandbox baseline
  const permNode = nodes.find(
    (n) => n.id === 'permission' || n.id === 'permissions' || n.name === '@deepseek-ai/dsh-permission-presets',
  );
  const permConfig = permNode?.config || {};
  const presets = permConfig.presets && typeof permConfig.presets === 'object' ? permConfig.presets : {};
  const defaultPreset = typeof permConfig.defaultPreset === 'string' ? permConfig.defaultPreset : '';
  const activePresetSpec = defaultPreset && presets[defaultPreset] ? presets[defaultPreset] : null;
  const activeSandbox = activePresetSpec?.sandbox || '';
  const activeApproval = activePresetSpec?.approval || '';

  if (!permNode) {
    addCheck('permissions', 'info', 'default_permissions', `${profileName} 未覆盖权限预设，将采用宿主默认策略`);
  } else if (activeSandbox === 'danger-full-access' && activeApproval === 'never') {
    addCheck(
      'permissions',
      'high',
      'perm_full_access_never',
      `${profileName} 默认权限为 danger-full-access + approval: never`,
      '生产或日常高风险目录建议切换为 workspace-write + approval: ask',
    );
  } else if (activeSandbox === 'danger-full-access' || activeApproval === 'never') {
    addCheck(
      'permissions',
      'warn',
      'perm_permissive',
      `${profileName} 默认权限较为宽松 (sandbox=${activeSandbox || 'default'}, approval=${activeApproval || 'default'})`,
      '建议按工作区边界收紧为 workspace-write + ask',
    );
  } else {
    addCheck(
      'permissions',
      'pass',
      'perm_confined',
      `${profileName} 默认权限受控 (${defaultPreset || 'custom'}: ${activeSandbox || 'confined'} / ${activeApproval || 'ask'})`,
    );
  }

  const shellTools = nodes.filter((n) => (n.id === 'tool-bash' || n.id === 'tool-pwsh') && !n.disabled);
  if (shellTools.length > 0 && activeSandbox === 'danger-full-access' && activeApproval === 'never') {
    addCheck(
      'permissions',
      'warn',
      'unconfined_shell_tools',
      `${profileName} 在无审批全权限下启用了终端工具 (${shellTools.map((n) => n.id).join(', ')})`,
      '建议启用 approval: ask 或仅在受控沙箱中执行 Shell 命令',
    );
  }

  // 2. Developer & experimental flags
  const acctNode = nodes.find(
    (n) => n.id === 'ui-settings-account' || n.name === '@deepseek-ai/dsh-client-ui-settings-account',
  );
  if (acctNode?.config?.developerTools === true) {
    addCheck('developer', 'info', 'developer_tools_enabled', `${profileName} 已开启 developerTools: true`);
  }
  const debugNodes = nodes.filter(
    (n) => !n.disabled && (n.config?.debug === true || n.config?.developerMode === true),
  );
  if (debugNodes.length > 0) {
    addCheck(
      'developer',
      'warn',
      'debug_flags_enabled',
      `${profileName} 有 ${debugNodes.length} 个组件启用了 debug/developerMode`,
    );
  }

  const deps = pkg && pkg.dependencies && typeof pkg.dependencies === 'object' ? Object.entries(pkg.dependencies) : [];
  const experimentalCount = deps.filter(([k]) => k.startsWith('@deepseek-ai/dsh-experimental-')).length;
  if (experimentalCount > 0) {
    addCheck('developer', 'info', 'experimental_bundles', `${profileName} 挂载了 ${experimentalCount} 个实验性扩展包`);
  }
  const unpinnedSources = deps
    .map(([name, spec]) => ({ name, sourceKind: classifyDependencySpec(spec) }))
    .filter((d) => d.sourceKind !== 'registry');
  if (unpinnedSources.length > 0) {
    addCheck(
      'developer',
      'info',
      'non_registry_deps',
      `${profileName} 含 ${unpinnedSources.length} 个本地链接或 Git 依赖 (${unpinnedSources.map((d) => `${d.name}[${d.sourceKind}]`).join(', ')})`,
      '迁移至其他机器时需注意对应本地目录或仓库可达性',
    );
  }

  // 3. Network & bridge exposure
  const webSrv = nodes.find((n) => n.id === 'webServer' || n.name === '@deepseek-ai/dsh-host-webserver');
  if (webSrv && !webSrv.disabled && String(webSrv.config?.host || '').trim() === '0.0.0.0') {
    addCheck(
      'network',
      'high',
      'webserver_bind_all',
      `${profileName} webServer 监听 host: 0.0.0.0（全网卡暴露）`,
      '若非局域网远程访问需要，建议改回 127.0.0.1',
    );
  }
  const connNode = nodes.find((n) => n.id === 'client-connection' || n.name === '@deepseek-ai/dsh-client-connection');
  const trustedHosts = Array.isArray(connNode?.config?.trustedHosts) ? connNode.config.trustedHosts : [];
  const remoteTrusted = trustedHosts.filter((h) => !isLoopbackHostOrUrl(String(h)));
  if (remoteTrusted.length > 0) {
    addCheck(
      'network',
      'warn',
      'non_loopback_trusted_hosts',
      `${profileName} client-connection 配置了 ${remoteTrusted.length} 个非回环 trustedHosts`,
    );
  }

  const ext = inspectExtensions(dshHome, profileName);
  const remoteMcps = ext.mcpServers.filter((m) => !m.disabled && m.url && !isLoopbackHostOrUrl(m.url));
  if (remoteMcps.length > 0) {
    addCheck(
      'network',
      'warn',
      'remote_mcp_endpoints',
      `${profileName} 启用了 ${remoteMcps.length} 个远程 HTTP/SSE MCP 服务 (${remoteMcps.map((m) => m.id).join(', ')})`,
      '请确认远程 MCP 端点受信任且通信加密',
    );
  }

  const activeBridges = nodes.filter(
    (n) => !n.disabled && (BRIDGE_NODE_RE.test(n.id || '') || BRIDGE_NODE_RE.test(n.name || '')),
  );
  if (activeBridges.length > 0) {
    addCheck(
      'network',
      'info',
      'external_bridges_active',
      `${profileName} 启用了 ${activeBridges.length} 个外连/Webhook/中继组件`,
    );
  }

  const routing = inspectModelRouting(dshHome, { target: profileName, ctx });
  const inlineKeyProviders = routing.providers.filter((p) => p.hasInlineApiKey);
  if (inlineKeyProviders.length > 0) {
    addCheck(
      'network',
      'high',
      'inline_provider_apikey',
      `${profileName} 中存在内联明文 apiKey 的模型提供商 (${inlineKeyProviders.map((p) => p.id).join(', ')})`,
      '请迁移至 .credentials.yaml 并使用 apiKeyEnv 引用',
    );
  }
  const httpProviders = routing.providers.filter((p) => p.checks.some((c) => c.code === 'insecure_http_url'));
  if (httpProviders.length > 0) {
    addCheck(
      'network',
      'warn',
      'http_provider_endpoints',
      `${profileName} 有 ${httpProviders.length} 个非回环提供商使用明文 http://`,
    );
  }

  return {
    profile: profileName,
    defaultPreset: defaultPreset || '(default)',
    sandbox: activeSandbox || 'unknown',
    approval: activeApproval || 'unknown',
    developerTools: Boolean(acctNode?.config?.developerTools),
    experimentalCount,
    unpinnedDepCount: unpinnedSources.length,
    remoteMcpCount: remoteMcps.length,
    checks,
  };
}

/**
 * L0 read-only host security baseline audit covering permission presets,
 * developer flags, network/bridge exposure, and credential file posture.
 */
export function inspectSecurityBaseline(dshHome, options = {}) {
  const rawTarget = String(options.target || '').trim().toLowerCase();
  const active = detectActiveProfile({ ctx: options.ctx, dshHome });
  const existingProfiles = discoverProfiles(dshHome);

  let targetList;
  let effectiveTarget;
  if (rawTarget === 'all') {
    targetList = existingProfiles.length > 0 ? existingProfiles : [active];
    effectiveTarget = 'all';
  } else {
    const norm = normalizeProfileTarget(rawTarget) || active;
    targetList = [norm];
    effectiveTarget = norm;
  }

  const profileSummaries = [];
  const checks = [];

  for (const pName of targetList) {
    const res = auditSingleProfileBaseline(dshHome, pName, options.ctx);
    profileSummaries.push({
      profile: res.profile,
      defaultPreset: res.defaultPreset,
      sandbox: res.sandbox,
      approval: res.approval,
      developerTools: res.developerTools,
      experimentalCount: res.experimentalCount,
      unpinnedDepCount: res.unpinnedDepCount,
      remoteMcpCount: res.remoteMcpCount,
    });
    checks.push(...res.checks);
  }

  // 4. Credential file posture (metadata & filename count only; NEVER reads secret values)
  const maskedCreds = inspectCredentialKeysMasked(dshHome);
  if (!maskedCreds.present) {
    checks.push({
      profile: 'global',
      category: 'credentials',
      severity: 'warn',
      code: 'creds_missing',
      message: '.credentials.yaml 尚未初始化',
      suggestion: '在凭据页签写入任一环境变量键即可初始化安全凭据库',
    });
  } else {
    checks.push({
      profile: 'global',
      category: 'credentials',
      severity: 'pass',
      code: 'creds_present',
      message: `.credentials.yaml 已就绪（含 ${maskedCreds.count} 个键，其中 ${maskedCreds.protectedCount} 个 OAuth 受保护块）`,
    });
    if (process.platform !== 'win32') {
      try {
        const st = fs.statSync(maskedCreds.path);
        if ((st.mode & 0o077) !== 0) {
          checks.push({
            profile: 'global',
            category: 'credentials',
            severity: 'warn',
            code: 'creds_loose_mode',
            message: `.credentials.yaml 权限位偏宽 (${(st.mode & 0o777).toString(8)})`,
            suggestion: '建议收紧为 0600 仅当前用户可读',
          });
        }
      } catch {
        // Ignore stat errors on virtual mounts.
      }
    }
  }

  let credBakCount = 0;
  try {
    if (fs.existsSync(dshHome)) {
      credBakCount = fs
        .readdirSync(dshHome)
        .filter((f) => f.startsWith('.credentials.yaml.bak'))
        .length;
    }
  } catch {
    credBakCount = 0;
  }
  if (credBakCount > 0) {
    checks.push({
      profile: 'global',
      category: 'credentials',
      severity: 'info',
      code: 'creds_bak_files',
      message: `检测到 ${credBakCount} 份历史 .credentials.yaml.bak* 凭据备份（已受保护跳过清理）`,
      suggestion: '确认不再需要旧备份后可在维护前手工离线归档',
    });
  }

  const counts = {
    high: checks.filter((c) => c.severity === 'high').length,
    warn: checks.filter((c) => c.severity === 'warn').length,
    info: checks.filter((c) => c.severity === 'info').length,
    pass: checks.filter((c) => c.severity === 'pass').length,
  };

  let posture = 'balanced';
  if (counts.high > 0) posture = 'review-needed';
  else if (counts.warn > 0) posture = 'permissive';
  else if (counts.pass > 0) posture = 'hardened';

  return {
    ok: true,
    target: effectiveTarget,
    inspectedProfiles: targetList,
    posture,
    counts,
    profiles: profileSummaries,
    checks,
  };
}

function extractPermissionsBlock(nodes) {
  const permNode = nodes.find(
    (n) => n.id === 'permission' || n.id === 'permissions' || n.name === '@deepseek-ai/dsh-permission-presets',
  );
  if (!permNode) return null;
  const cfg = permNode.config && typeof permNode.config === 'object' ? permNode.config : {};
  const presets = {};
  if (cfg.presets && typeof cfg.presets === 'object') {
    for (const [k, v] of Object.entries(cfg.presets)) {
      if (!v || typeof v !== 'object') continue;
      presets[k] = {
        sandbox: typeof v.sandbox === 'string' ? v.sandbox : 'workspace-write',
        approval: typeof v.approval === 'string' ? v.approval : 'ask',
      };
    }
  }
  return {
    defaultPreset: typeof cfg.defaultPreset === 'string' ? cfg.defaultPreset : '',
    presets,
  };
}

/**
 * L0/L1 export of a zero-secret, zero-path Sanitized Blueprint JSON.
 */
export function exportSanitizedBlueprint(dshHome, options = {}) {
  const target = normalizeProfileTarget(options.target) || detectActiveProfile({ ctx: options.ctx, dshHome });
  const profileDir = path.join(dshHome, 'profiles', target);
  if (!fs.existsSync(profileDir)) {
    return { ok: false, error: `未找到 ${target} 运行档案目录` };
  }

  const pkg = safeReadJson(path.join(profileDir, 'package.json')) || {};
  const patchText = safeReadText(path.join(profileDir, 'cordis.patch.yml')) || '';
  const nodes = collectPatchNodes(parseYamlStructure(patchText));
  const ext = inspectExtensions(dshHome, target);
  const routing = inspectModelRouting(dshHome, { target, ctx: options.ctx });
  const skillsRes = inspectSkills(dshHome, [], { activeProfile: target });

  const dependencies = {};
  if (pkg.dependencies && typeof pkg.dependencies === 'object') {
    for (const [depName, spec] of Object.entries(pkg.dependencies)) {
      const s = String(spec || '');
      if (s.startsWith('link:') || s.startsWith('file:')) {
        dependencies[depName] = '<LOCAL_LINK_REDACTED>';
      } else if (SECRET_LITERAL_RE.test(s)) {
        dependencies[depName] = '<REDACTED>';
      } else {
        dependencies[depName] = s;
      }
    }
  }

  const bundles = Array.isArray(pkg?.dsh?.profile?.bundles)
    ? [...pkg.dsh.profile.bundles]
    : pkg?.dsh?.bundles && typeof pkg.dsh.bundles === 'object'
      ? Object.keys(pkg.dsh.bundles)
      : [];

  const providers = routing.providers.map((p) => ({
    id: p.id,
    displayName: p.displayName,
    api: p.api || p.effectiveApi,
    baseURL: p.baseURL || '',
    apiKeyEnv: p.apiKeyEnv || '',
    reasoning: p.reasoning || undefined,
    cacheRetention: p.cacheRetention || undefined,
    models: p.models.map((m) => ({
      id: m.id,
      name: m.name,
      disabled: m.disabled,
      input: m.input,
      ...(m.contextWindow ? { contextWindow: m.contextWindow } : {}),
      ...(m.maxTokens ? { maxTokens: m.maxTokens } : {}),
    })),
  }));

  const mcpServers = ext.mcpServers.map((m) => {
    const rawNode = nodes.find((n) => n.kind === 'insert' && n.id === m.id);
    const cfg = rawNode?.config && typeof rawNode.config === 'object' ? rawNode.config : {};
    const cmdSanitized = sanitizeMcpCommandAndArgs(cfg.command || m.command || '', cfg.args || []);
    const envKeys = cfg.env && typeof cfg.env === 'object' ? Object.keys(cfg.env) : [];
    const headerKeys = cfg.headers && typeof cfg.headers === 'object' ? Object.keys(cfg.headers) : [];
    return {
      id: m.id,
      serverName: m.serverName || m.id,
      transport: m.transport || 'stdio',
      disabled: Boolean(m.disabled),
      ...(cmdSanitized.command ? { command: cmdSanitized.command } : {}),
      ...(cmdSanitized.args.length > 0 ? { args: cmdSanitized.args } : {}),
      ...(m.url ? { url: sanitizeUrlForDisplay(m.url) } : {}),
      ...(m.toolCallTimeoutMs ? { toolCallTimeoutMs: m.toolCallTimeoutMs } : {}),
      ...(envKeys.length > 0 ? { envKeys } : {}),
      ...(headerKeys.length > 0 ? { headerKeys } : {}),
      requiresLocalPath: cmdSanitized.hasPlaceholder,
    };
  });

  const permissions = extractPermissionsBlock(nodes);

  const skills = (skillsRes.skills || [])
    .filter((sk) => sk.writable)
    .map((sk) => ({
      name: sk.name,
      scope: sk.scope,
      modelVisible: Boolean(sk.modelVisible),
      userInvocable: Boolean(sk.userInvocable),
    }));

  const requiredEnvSet = new Set();
  for (const p of providers) {
    if (p.apiKeyEnv) requiredEnvSet.add(p.apiKeyEnv);
  }
  for (const m of mcpServers) {
    for (const ek of m.envKeys || []) requiredEnvSet.add(ek);
  }

  const corePayload = {
    schemaVersion: BLUEPRINT_SCHEMA_VERSION,
    kind: BLUEPRINT_KIND,
    sanitized: true,
    exportedAt: new Date().toISOString(),
    sourceProfile: target,
    platform: process.platform,
    packageManifest: {
      bundles,
      dependencies,
    },
    permissions,
    providers,
    mcpServers,
    skills,
    requiredEnvKeys: Array.from(requiredEnvSet).sort(),
  };

  // Enforce zero home-path leakage across the serialized payload
  const sanitizedJson = sanitizeBlueprintOutputText(JSON.stringify(corePayload, null, 2));
  const cleanBlueprint = JSON.parse(sanitizedJson);
  cleanBlueprint.integritySha256 = crypto
    .createHash('sha256')
    .update(JSON.stringify({
      packageManifest: cleanBlueprint.packageManifest,
      permissions: cleanBlueprint.permissions,
      providers: cleanBlueprint.providers,
      mcpServers: cleanBlueprint.mcpServers,
      skills: cleanBlueprint.skills,
      requiredEnvKeys: cleanBlueprint.requiredEnvKeys,
    }), 'utf8')
    .digest('hex');

  let savedPath = null;
  if (options.saveToFile) {
    const targetFile = options.outPath
      ? path.resolve(String(options.outPath))
      : path.join(
          dshHome,
          'guard-state',
          'blueprints',
          `blueprint-${target}-${new Date().toISOString().replace(/[:.]/g, '-')}.json`,
        );
    atomicWriteText(targetFile, `${JSON.stringify(cleanBlueprint, null, 2)}\n`);
    savedPath = targetFile;
    appendAuditEntry(dshHome, {
      action: 'blueprint.export',
      target,
      summary: `导出脱敏环境蓝图 (${cleanBlueprint.providers.length} 提供商, ${cleanBlueprint.mcpServers.length} MCP)`,
      ok: true,
    });
  }

  return {
    ok: true,
    target,
    savedPath,
    blueprint: cleanBlueprint,
  };
}

function scanObjectForSecrets(val, pathHint = '', depth = 0) {
  if (depth > 8 || val === null || val === undefined) return null;
  if (typeof val === 'string') {
    if (SECRET_LITERAL_RE.test(val)) {
      return `检测到疑似明文密钥/令牌字面量 (${pathHint})`;
    }
    return null;
  }
  if (Array.isArray(val)) {
    for (let i = 0; i < val.length; i += 1) {
      const hit = scanObjectForSecrets(val[i], `${pathHint}[${i}]`, depth + 1);
      if (hit) return hit;
    }
    return null;
  }
  if (typeof val === 'object') {
    for (const [k, v] of Object.entries(val)) {
      if (/^apiKey$/i.test(k) || (SENSITIVE_PROP_RE.test(k) && !/^(?:apiKeyEnv|envKeys|headerKeys|requiredEnvKeys)$/i.test(k))) {
        if (typeof v === 'string' && v.trim() && !v.startsWith('${env:') && v !== '<REDACTED>') {
          return `蓝图包含敏感字段 "${k}" (${pathHint}.${k})`;
        }
      }
      const hit = scanObjectForSecrets(v, pathHint ? `${pathHint}.${k}` : k, depth + 1);
      if (hit) return hit;
    }
  }
  return null;
}

/**
 * Validate a sanitized blueprint payload against schema, bounds, safe identifiers, and zero-secret rules.
 */
export function validateBlueprint(blueprint) {
  if (!blueprint || typeof blueprint !== 'object' || Array.isArray(blueprint)) {
    return { valid: false, error: '蓝图必须是 JSON 对象' };
  }
  if (blueprint.schemaVersion !== BLUEPRINT_SCHEMA_VERSION) {
    return { valid: false, error: `不支持的蓝图版本 schemaVersion=${blueprint.schemaVersion}` };
  }
  if (blueprint.kind !== BLUEPRINT_KIND) {
    return { valid: false, error: `无效的蓝图类型 kind=${blueprint.kind}` };
  }
  const secretHit = scanObjectForSecrets(blueprint, 'blueprint');
  if (secretHit) {
    return { valid: false, error: `拒绝导入未脱敏蓝图: ${secretHit}` };
  }

  const providers = Array.isArray(blueprint.providers) ? blueprint.providers : [];
  const mcpServers = Array.isArray(blueprint.mcpServers) ? blueprint.mcpServers : [];
  const skills = Array.isArray(blueprint.skills) ? blueprint.skills : [];

  if (providers.length > MAX_BLUEPRINT_PROVIDERS) {
    return { valid: false, error: `提供商数量超出上限 (${MAX_BLUEPRINT_PROVIDERS})` };
  }
  if (mcpServers.length > MAX_BLUEPRINT_MCPS) {
    return { valid: false, error: `MCP 数量超出上限 (${MAX_BLUEPRINT_MCPS})` };
  }
  if (skills.length > MAX_BLUEPRINT_SKILLS) {
    return { valid: false, error: `Skill 数量超出上限 (${MAX_BLUEPRINT_SKILLS})` };
  }

  for (const p of providers) {
    if (!p || typeof p !== 'object' || !SAFE_IDENTIFIER_RE.test(String(p.id || ''))) {
      return { valid: false, error: `非法提供商 ID: ${p?.id}` };
    }
    if (p.apiKeyEnv && !SAFE_ENV_KEY_RE.test(String(p.apiKeyEnv))) {
      return { valid: false, error: `非法凭据环境变量名: ${p.apiKeyEnv}` };
    }
    if (Array.isArray(p.models)) {
      for (const m of p.models) {
        if (!m || typeof m !== 'object' || !SAFE_IDENTIFIER_RE.test(String(m.id || ''))) {
          return { valid: false, error: `非法模型 ID: ${m?.id}` };
        }
      }
    }
  }

  for (const m of mcpServers) {
    if (!m || typeof m !== 'object' || !SAFE_IDENTIFIER_RE.test(String(m.id || ''))) {
      return { valid: false, error: `非法 MCP ID: ${m?.id}` };
    }
  }

  return { valid: true };
}

/**
 * L0 dry-run planning for importing a sanitized blueprint into a DSH profile.
 */
export function planBlueprintImport(dshHome, blueprint, options = {}) {
  const check = validateBlueprint(blueprint);
  if (!check.valid) return { ok: false, error: check.error };

  const target = normalizeProfileTarget(options.target) || detectActiveProfile({ ctx: options.ctx, dshHome });
  const overwrite = options.overwrite === true;
  const requestedSections = Array.isArray(options.sections) && options.sections.length > 0
    ? options.sections.filter((s) => BLUEPRINT_SECTIONS.includes(s))
    : [...BLUEPRINT_SECTIONS];
  const sectionSet = new Set(requestedSections);

  const profileDir = path.join(dshHome, 'profiles', target);
  const pkg = safeReadJson(path.join(profileDir, 'package.json')) || {};
  const existingDeps = new Set(Object.keys(pkg.dependencies || {}));
  const patchText = safeReadText(path.join(profileDir, 'cordis.patch.yml')) || '';
  const nodes = collectPatchNodes(parseYamlStructure(patchText));
  const routing = inspectModelRouting(dshHome, { target, ctx: options.ctx });
  const ext = inspectExtensions(dshHome, target);
  const skillsRes = inspectSkills(dshHome, [], { activeProfile: target });
  const maskedCreds = inspectCredentialKeysMasked(dshHome);
  const readyKeys = new Set(maskedCreds.keys.filter((k) => k.present || k.envSet).map((k) => k.key));

  const existingProviderIds = new Set(routing.providers.map((p) => p.id));
  const providerPlan = { add: [], update: [], skipExisting: [] };
  if (sectionSet.has('providers')) {
    for (const p of blueprint.providers || []) {
      if (!existingProviderIds.has(p.id)) providerPlan.add.push(p.id);
      else if (overwrite) providerPlan.update.push(p.id);
      else providerPlan.skipExisting.push(p.id);
    }
  }

  const existingMcpIds = new Set(ext.mcpServers.map((m) => m.id));
  const mcpPlan = { add: [], update: [], skipExisting: [], placeholderDisabled: [] };
  if (sectionSet.has('mcp-servers')) {
    for (const m of blueprint.mcpServers || []) {
      const hasPlaceholder = Boolean(
        m.requiresLocalPath ||
        String(m.command || '').includes('<LOCAL_PATH>') ||
        (Array.isArray(m.args) && m.args.some((a) => String(a).includes('<LOCAL_PATH>'))),
      );
      if (!existingMcpIds.has(m.id)) {
        mcpPlan.add.push(m.id);
        if (hasPlaceholder) mcpPlan.placeholderDisabled.push(m.id);
      } else if (overwrite) {
        mcpPlan.update.push(m.id);
        if (hasPlaceholder) mcpPlan.placeholderDisabled.push(m.id);
      } else {
        mcpPlan.skipExisting.push(m.id);
      }
    }
  }

  const currentPerms = extractPermissionsBlock(nodes);
  const incomingPerms = blueprint.permissions || null;
  const permissionsPlan = {
    included: sectionSet.has('permissions') && Boolean(incomingPerms),
    currentDefaultPreset: currentPerms?.defaultPreset || '',
    incomingDefaultPreset: incomingPerms?.defaultPreset || '',
    willChange: false,
  };
  if (permissionsPlan.included && incomingPerms) {
    if (!currentPerms || (overwrite && JSON.stringify(currentPerms) !== JSON.stringify(incomingPerms))) {
      permissionsPlan.willChange = true;
    } else if (!currentPerms.defaultPreset && incomingPerms.defaultPreset) {
      permissionsPlan.willChange = true;
    }
  }

  const localWritableSkills = new Map(
    (skillsRes.skills || []).filter((s) => s.writable).map((s) => [s.name, s]),
  );
  const skillPlan = { update: [], unchanged: [], missingLocal: [] };
  if (sectionSet.has('skills')) {
    for (const sk of blueprint.skills || []) {
      const local = localWritableSkills.get(sk.name);
      if (!local) {
        skillPlan.missingLocal.push(sk.name);
      } else if (
        Boolean(local.modelVisible) !== Boolean(sk.modelVisible) ||
        Boolean(local.userInvocable) !== Boolean(sk.userInvocable)
      ) {
        skillPlan.update.push({
          id: local.id,
          name: sk.name,
          modelVisible: Boolean(sk.modelVisible),
          userInvocable: Boolean(sk.userInvocable),
          fingerprint: local.fingerprint,
        });
      } else {
        skillPlan.unchanged.push(sk.name);
      }
    }
  }

  const incomingDeps = blueprint.packageManifest?.dependencies || {};
  const missingDependencies = Object.entries(incomingDeps)
    .filter(([depName]) => !depName.startsWith('@deepseek-ai/') && !existingDeps.has(depName))
    .map(([name, spec]) => ({ name, spec: String(spec) }));

  const requiredEnvKeys = Array.isArray(blueprint.requiredEnvKeys) ? blueprint.requiredEnvKeys : [];
  const missingCredentials = requiredEnvKeys.filter((k) => !readyKeys.has(k));

  const totalChanges =
    providerPlan.add.length +
    providerPlan.update.length +
    mcpPlan.add.length +
    mcpPlan.update.length +
    (permissionsPlan.willChange ? 1 : 0) +
    skillPlan.update.length;

  return {
    ok: true,
    target,
    overwrite,
    sections: requestedSections,
    providers: providerPlan,
    mcpServers: mcpPlan,
    permissions: permissionsPlan,
    skills: skillPlan,
    missingDependencies,
    missingCredentials,
    totalChanges,
  };
}

function serializeProviderYamlLines(p, baseIndent) {
  const i0 = ' '.repeat(baseIndent);
  const i1 = ' '.repeat(baseIndent + 2);
  const i2 = ' '.repeat(baseIndent + 4);
  const i3 = ' '.repeat(baseIndent + 6);
  const lines = [`${i0}${quoteYamlId(p.id)}:`];
  if (p.displayName) lines.push(`${i1}displayName: ${formatBlueprintYamlScalar(p.displayName)}`);
  if (p.apiKeyEnv) lines.push(`${i1}apiKeyEnv: ${formatBlueprintYamlScalar(p.apiKeyEnv)}`);
  if (p.api) lines.push(`${i1}api: ${formatBlueprintYamlScalar(p.api)}`);
  if (p.baseURL) lines.push(`${i1}baseURL: ${formatBlueprintYamlScalar(p.baseURL)}`);
  if (p.reasoning) lines.push(`${i1}reasoning: ${formatBlueprintYamlScalar(p.reasoning)}`);
  if (p.cacheRetention) lines.push(`${i1}cacheRetention: ${formatBlueprintYamlScalar(p.cacheRetention)}`);
  if (Array.isArray(p.models) && p.models.length > 0) {
    lines.push(`${i1}models:`);
    for (const m of p.models) {
      const prefix = m.disabled ? '# [dsh-guard:disabled] ' : '';
      lines.push(`${i2}${prefix}- id: ${formatBlueprintYamlScalar(m.id)}`);
      if (m.name) lines.push(`${i3}${prefix}name: ${formatBlueprintYamlScalar(m.name)}`);
      if (Number.isFinite(Number(m.contextWindow)) && Number(m.contextWindow) > 0) {
        lines.push(`${i3}${prefix}contextWindow: ${Math.round(Number(m.contextWindow))}`);
      }
      if (Number.isFinite(Number(m.maxTokens)) && Number(m.maxTokens) > 0) {
        lines.push(`${i3}${prefix}maxTokens: ${Math.round(Number(m.maxTokens))}`);
      }
      if (Array.isArray(m.input) && m.input.length > 0) {
        lines.push(`${i3}${prefix}input:`);
        for (const mod of m.input) {
          lines.push(`${i3}  ${prefix}- ${formatBlueprintYamlScalar(mod)}`);
        }
      }
    }
  }
  return lines;
}

function serializeMcpInsertBlockLines(m, listIndent, forceDisabled) {
  const i0 = ' '.repeat(listIndent);
  const i1 = ' '.repeat(listIndent + 2);
  const i2 = ' '.repeat(listIndent + 4);
  const i3 = ' '.repeat(listIndent + 6);
  const lines = [
    `${i0}- insert:`,
    `${i1}id: ${formatBlueprintYamlScalar(m.id)}`,
    `${i1}name: "@deepseek-ai/dsh-mcp-client"`,
  ];
  if (m.disabled || forceDisabled) {
    lines.push(`${i1}disabled: true`);
  }
  lines.push(`${i1}config:`);
  lines.push(`${i2}serverName: ${formatBlueprintYamlScalar(m.serverName || m.id)}`);
  lines.push(`${i2}transport: ${formatBlueprintYamlScalar(m.transport || 'stdio')}`);
  if (m.command) lines.push(`${i2}command: ${formatBlueprintYamlScalar(m.command)}`);
  if (Array.isArray(m.args) && m.args.length > 0) {
    lines.push(`${i2}args:`);
    for (const arg of m.args) {
      lines.push(`${i3}- ${formatBlueprintYamlScalar(arg)}`);
    }
  }
  if (m.url) lines.push(`${i2}url: ${formatBlueprintYamlScalar(m.url)}`);
  if (Number.isFinite(Number(m.toolCallTimeoutMs)) && Number(m.toolCallTimeoutMs) >= 5000) {
    lines.push(`${i2}toolCallTimeoutMs: ${Math.round(Number(m.toolCallTimeoutMs))}`);
  }
  return lines;
}

function serializePermissionsBlockLines(perms, listIndent) {
  const i0 = ' '.repeat(listIndent);
  const i1 = ' '.repeat(listIndent + 2);
  const i2 = ' '.repeat(listIndent + 4);
  const i3 = ' '.repeat(listIndent + 6);
  const i4 = ' '.repeat(listIndent + 8);
  const lines = [
    `${i0}- id: permission`,
    `${i1}name: "@deepseek-ai/dsh-permission-presets"`,
    `${i1}config:`,
  ];
  if (perms.presets && Object.keys(perms.presets).length > 0) {
    lines.push(`${i2}presets:`);
    for (const [key, spec] of Object.entries(perms.presets)) {
      lines.push(`${i3}${quoteYamlId(key)}:`);
      lines.push(`${i4}sandbox: ${formatBlueprintYamlScalar(spec.sandbox || 'workspace-write')}`);
      lines.push(`${i4}approval: ${formatBlueprintYamlScalar(spec.approval || 'ask')}`);
    }
  }
  if (perms.defaultPreset) {
    lines.push(`${i2}defaultPreset: ${formatBlueprintYamlScalar(perms.defaultPreset)}`);
  }
  return lines;
}

/**
 * L2 transactional guided import of a sanitized blueprint into `profiles/<target>/cordis.patch.yml`
 * and local writable skills. Never installs packages or writes plaintext secrets.
 */
export function applyBlueprintImport(dshHome, blueprint, options = {}) {
  const plan = planBlueprintImport(dshHome, blueprint, options);
  if (!plan.ok) return plan;

  const dryRun = options.dryRun === true;
  if (dryRun || plan.totalChanges === 0) {
    return {
      ...plan,
      dryRun,
      applied: false,
      message: plan.totalChanges === 0
        ? '目标档案已与所选蓝图区块对齐，无需写入变更'
        : `Dry-Run 预计应用 ${plan.totalChanges} 项蓝图变更`,
    };
  }

  const target = plan.target;
  const profileDir = path.join(dshHome, 'profiles', target);
  fs.mkdirSync(profileDir, { recursive: true });
  const patchPath = path.join(profileDir, 'cordis.patch.yml');
  const existingText = safeReadText(patchPath) || '';

  const preSnap = createSnapshot(
    dshHome,
    target,
    'auto-blueprint',
    `导入脱敏蓝图至 ${target} 前自动快照`,
  );

  let lines = existingText ? existingText.replace(/\r\n/g, '\n').split('\n') : [];
  while (lines.length > 0 && lines[lines.length - 1] === '') lines.pop();

  // Detect top-level list indent
  let listIndent = 0;
  for (const line of lines) {
    const t = line.trimStart();
    if (t === '-' || t.startsWith('- ')) {
      listIndent = line.length - t.length;
      break;
    }
  }

  const providerTargets = new Set([...plan.providers.add, ...plan.providers.update]);
  if (providerTargets.size > 0) {
    const incomingById = new Map(
      (blueprint.providers || []).filter((p) => providerTargets.has(p.id)).map((p) => [p.id, p]),
    );
    const parsed = parseYamlStructure(lines.join('\n'));
    const nodes = collectPatchNodes(parsed);
    const llmNode = nodes.find(
      (n) => n.id === 'llm-pi-ai' || n.name === '@deepseek-ai/dsh-llm-pi-ai',
    );
    if (!llmNode) {
      const i0 = ' '.repeat(listIndent);
      const i1 = ' '.repeat(listIndent + 2);
      const i2 = ' '.repeat(listIndent + 4);
      lines.push(`${i0}- id: llm-pi-ai`);
      lines.push(`${i1}name: "@deepseek-ai/dsh-llm-pi-ai"`);
      lines.push(`${i1}config:`);
      lines.push(`${i2}providers:`);
      for (const p of incomingById.values()) {
        lines.push(...serializeProviderYamlLines(p, listIndent + 6));
      }
    } else {
      // Append or replace inside existing llm-pi-ai block using routing parser
      const currentText = `${lines.join('\n')}\n`;
      const routingDoc = parsePiAiRoutingDocForPatch(currentText);
      if (routingDoc.found && routingDoc.providersLineIdx !== -1) {
        const toAppend = [];
        const replacements = [];
        for (const [pid, pObj] of incomingById.entries()) {
          const existingProv = routingDoc.providers.find((ep) => ep.id === pid);
          if (existingProv) {
            replacements.push({
              startLine: existingProv.startLine,
              endLine: existingProv.endLine,
              newLines: serializeProviderYamlLines(pObj, routingDoc.providerKeyIndent),
            });
          } else {
            toAppend.push(...serializeProviderYamlLines(pObj, routingDoc.providerKeyIndent));
          }
        }
        replacements.sort((a, b) => b.startLine - a.startLine);
        for (const rep of replacements) {
          lines.splice(rep.startLine, rep.endLine - rep.startLine + 1, ...rep.newLines);
        }
        if (toAppend.length > 0) {
          // Re-locate end of llm-pi-ai providers block cleanly
          const reDoc = parsePiAiRoutingDocForPatch(`${lines.join('\n')}\n`);
          const insertAt = reDoc.providersEndLine + 1;
          lines.splice(insertAt, 0, ...toAppend);
        }
      }
    }
  }

  const mcpTargets = new Set([...plan.mcpServers.add, ...plan.mcpServers.update]);
  if (mcpTargets.size > 0) {
    const placeholderSet = new Set(plan.mcpServers.placeholderDisabled);
    const parsed = parseYamlStructure(lines.join('\n'));
    const nodes = collectPatchNodes(parsed);
    const toReplace = [];
    const toAppend = [];
    for (const m of blueprint.mcpServers || []) {
      if (!mcpTargets.has(m.id)) continue;
      const newBlock = serializeMcpInsertBlockLines(m, listIndent, placeholderSet.has(m.id));
      const existingNode = nodes.find((n) => n.kind === 'insert' && n.id === m.id && Array.isArray(n.lineRange));
      if (existingNode && existingNode.lineRange) {
        // Only replace standalone single-item insert blocks safely; otherwise append override
        const [s, e] = existingNode.lineRange;
        const firstClean = (lines[s] || '').trimStart();
        if (firstClean.startsWith('- insert:') || firstClean === '- insert:') {
          toReplace.push({ startLine: s, endLine: e, newLines: newBlock });
          continue;
        }
      }
      toAppend.push(...newBlock);
    }
    toReplace.sort((a, b) => b.startLine - a.startLine);
    for (const rep of toReplace) {
      lines.splice(rep.startLine, rep.endLine - rep.startLine + 1, ...rep.newLines);
    }
    if (toAppend.length > 0) {
      lines.push(...toAppend);
    }
  }

  if (plan.permissions.willChange && blueprint.permissions) {
    const parsed = parseYamlStructure(lines.join('\n'));
    const nodes = collectPatchNodes(parsed);
    const existingPerm = nodes.find(
      (n) =>
        (n.id === 'permission' || n.id === 'permissions' || n.name === '@deepseek-ai/dsh-permission-presets') &&
        Array.isArray(n.lineRange),
    );
    const permLines = serializePermissionsBlockLines(blueprint.permissions, listIndent);
    if (existingPerm) {
      const [s, e] = existingPerm.lineRange;
      lines.splice(s, e - s + 1, ...permLines);
    } else {
      lines.push(...permLines);
    }
  }

  const finalBody = lines.length > 0 ? `${lines.join('\n').replace(/\n+$/, '')}\n` : '';
  atomicWriteText(patchPath, finalBody);

  // Apply matching local skill visibility switches
  for (const sk of plan.skills.update) {
    toggleSkillVisibility(
      dshHome,
      sk.id,
      { modelVisible: sk.modelVisible, userInvocable: sk.userInvocable },
      { expectedFingerprint: sk.fingerprint, activeProfile: target },
    );
  }

  appendAuditEntry(dshHome, {
    action: 'blueprint.import',
    target,
    summary: `导入脱敏蓝图至 ${target} (${plan.totalChanges} 项变更, 缺依赖 ${plan.missingDependencies.length}, 缺凭据 ${plan.missingCredentials.length})`,
    snapshotId: preSnap.snapshot.id,
    ok: true,
  });

  return {
    ...plan,
    dryRun: false,
    applied: true,
    preSnapshotId: preSnap.snapshot.id,
    patchPath,
    restartHint: `已将蓝图导入 ${target}（共 ${plan.totalChanges} 项变更，已备份快照 ${preSnap.snapshot.id}，重启 DSH 生效）`,
  };
}

function parsePiAiRoutingDocForPatch(rawText) {
  const lines = rawText.replace(/\r\n/g, '\n').split('\n');
  // Reuse structural metadata via line scanning for providers block bounds
  const idx = lines.findIndex((l) => /^\s*(?:-\s+)?id:\s*["']?llm-pi-ai["']?\s*(?:#.*)?$/.test(l));
  if (idx === -1) return { found: false, providersLineIdx: -1 };
  const llmIndent = lines[idx].length - lines[idx].trimStart().length;
  let providersLineIdx = -1;
  let providersIndent = -1;
  let llmEnd = idx;
  for (let i = idx + 1; i < lines.length; i += 1) {
    const clean = lines[i].replace(/#.*$/, '');
    if (!clean.trim()) continue;
    const ind = clean.length - clean.trimStart().length;
    if (ind <= llmIndent) break;
    llmEnd = i;
    if (providersLineIdx === -1 && /^\s*providers:\s*(?:#.*)?$/.test(clean)) {
      providersLineIdx = i;
      providersIndent = ind;
    }
  }
  if (providersLineIdx === -1) return { found: true, providersLineIdx: -1 };
  let providersEndLine = providersLineIdx;
  let providerKeyIndent = providersIndent + 2;
  let foundFirstKey = false;
  const providers = [];
  for (let i = providersLineIdx + 1; i <= llmEnd; i += 1) {
    const clean = lines[i].replace(/#.*$/, '');
    if (!clean.trim()) continue;
    const ind = clean.length - clean.trimStart().length;
    if (ind <= providersIndent) break;
    providersEndLine = i;
    if (!foundFirstKey && !clean.trimStart().startsWith('-')) {
      providerKeyIndent = ind;
      foundFirstKey = true;
    }
    if (ind === providerKeyIndent && !clean.trimStart().startsWith('-')) {
      const m = clean.trimStart().match(/^([^:]+):/);
      if (m) providers.push({ id: m[1].trim().replace(/^["']|["']$/g, ''), startLine: i, endLine: i });
    }
  }
  for (let p = 0; p < providers.length; p += 1) {
    providers[p].endLine = p + 1 < providers.length ? providers[p + 1].startLine - 1 : providersEndLine;
    while (providers[p].endLine > providers[p].startLine && !lines[providers[p].endLine].trim()) {
      providers[p].endLine -= 1;
    }
  }
  return {
    found: true,
    providersLineIdx,
    providersIndent,
    providerKeyIndent,
    providersEndLine,
    providers,
  };
}

export function formatBaselineText(report) {
  if (!report || !report.ok) return report?.error || '安全基线审计失败';
  const c = report.counts || {};
  const lines = [
    `宿主安全基线体检 (${report.target}) · 态势: ${report.posture} · 高危 ${c.high || 0} / 警告 ${c.warn || 0} / 提示 ${c.info || 0} / 通过 ${c.pass || 0}`,
  ];
  for (const p of report.profiles || []) {
    lines.push(
      `- [${p.profile}] 权限预设=${p.defaultPreset} (${p.sandbox}/${p.approval}) · devTools=${p.developerTools} · 远程MCP=${p.remoteMcpCount}`,
    );
  }
  for (const ch of (report.checks || []).filter((x) => x.severity === 'high' || x.severity === 'warn')) {
    lines.push(`  * [${ch.severity.toUpperCase()}/${ch.category}] ${ch.message}`);
  }
  return lines.join('\n');
}

export function formatBlueprintPlanText(plan) {
  if (!plan || !plan.ok) return plan?.error || '蓝图预检失败';
  const lines = [
    `环境蓝图预检 (${plan.target}${plan.overwrite ? ' · 覆盖模式' : ''})：预计变更 ${plan.totalChanges} 项`,
    `- 提供商: 新增 ${plan.providers.add.length}, 更新 ${plan.providers.update.length}, 跳过已存在 ${plan.providers.skipExisting.length}`,
    `- MCP 服务: 新增 ${plan.mcpServers.add.length}, 更新 ${plan.mcpServers.update.length}, 跳过 ${plan.mcpServers.skipExisting.length}${plan.mcpServers.placeholderDisabled.length > 0 ? ` (含本机路径占位默认停用: ${plan.mcpServers.placeholderDisabled.join(', ')})` : ''}`,
    `- 权限预设: ${plan.permissions.willChange ? `将更新为 ${plan.permissions.incomingDefaultPreset || 'blueprint'}` : '无变更'}`,
    `- 本地技能: 更新 ${plan.skills.update.length}, 一致 ${plan.skills.unchanged.length}, 本机缺失 ${plan.skills.missingLocal.length}`,
  ];
  if (plan.missingDependencies.length > 0) {
    lines.push(`- 需手工补装第三方包 (${plan.missingDependencies.length}): ${plan.missingDependencies.map((d) => d.name).join(', ')}`);
  }
  if (plan.missingCredentials.length > 0) {
    lines.push(`- 需手工单向写入凭据 (${plan.missingCredentials.length}): ${plan.missingCredentials.join(', ')}`);
  }
  return lines.join('\n');
}
