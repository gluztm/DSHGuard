import { COPY_EN } from './en.js'
import { COPY_ZH } from './zh.js'

export const COPY = {
  zh: COPY_ZH,
  en: COPY_EN,
}

export function translateErrorMessage(raw, lang) {
  const msg = String(raw || '').trim()
  if (!msg) return ''
  const isEn = lang === 'en'
  if (msg === 'not_found' || msg === 'HTTP 404') {
    return isEn ? 'Companion endpoint not found (404)' : '未找到守护伴生后端接口（404）'
  }
  if (msg === 'unauthorized' || msg === 'HTTP 401') {
    return isEn ? 'Host session unauthorized (401) — refresh the DSH window' : '当前会话未通过宿主页鉴权（401），请刷新 DSH 窗口'
  }
  if (msg === 'forbidden' || msg === 'HTTP 403') {
    return isEn ? 'Host origin forbidden (403)' : '宿主拦截了本次请求来源（403）'
  }
  if (msg === 'invalid_json' || msg === 'invalid_json_object') {
    return isEn ? 'Input is not a valid JSON object' : '输入内容不是合法的 JSON 对象格式'
  }
  if (isEn) {
    const lastModelMatch = msg.match(/^提供商\s+(\S+)\s+至少需保留\s+1\s+个启用模型，无法停用最后一个活跃模型\s+(.+)$/)
    if (lastModelMatch) {
      return `Provider "${lastModelMatch[1]}" requires at least 1 active model; cannot disable the sole active model "${lastModelMatch[2]}".`
    }
    const secretBpMatch = msg.match(/^拒绝导入未脱敏蓝图:\s*(.+)$/)
    if (secretBpMatch) {
      const detail = secretBpMatch[1]
        .replace(/^蓝图包含敏感字段\s*/, 'Blueprint contains sensitive field ')
        .replace(/^蓝图内容命中敏感凭据模式\s*/, 'Blueprint matches secret pattern ')
      return `Rejected unsanitized blueprint: ${detail}`
    }
    const kindBpMatch = msg.match(/^无效的蓝图类型\s+kind=(.+)$/)
    if (kindBpMatch) {
      return `Invalid blueprint kind=${kindBpMatch[1]} (expected dsh-guard-sanitized-blueprint)`
    }
    if (/^变更单\s+\S+\s+当前状态为\s+/.test(msg)) {
      return msg.replace(/^变更单\s+(\S+)\s+当前状态为\s+(\S+)，无法重复审批执行$/, 'Change plan $1 is already "$2" and cannot be executed again.')
    }
    if (/^工单标题不能为空$/.test(msg)) return 'Ticket title cannot be empty.'
    if (/^未找到变更单\s+/.test(msg)) return msg.replace(/^未找到变更单\s+/, 'Change plan not found: ')
    if (/^未找到工单\s+/.test(msg)) return msg.replace(/^未找到工单\s+/, 'Ticket not found: ')
  }
  return msg
}

export function translateIssueText(raw, lang) {
  const msg = String(raw || '').trim()
  if (lang !== 'en' || !msg) return msg
  if (/^配置中引用的凭据键缺失:\s*(.+)$/.test(msg)) {
    return msg.replace(/^配置中引用的凭据键缺失:\s*/, 'Missing credential key referenced in config: ')
  }
  if (/^(.+) 存在 (\d+) 处断裂符号链接/.test(msg)) {
    return msg.replace(/^(.+?) 存在 (\d+) 处断裂符号链接.*$/, '$1 has $2 broken module symlink(s)')
  }
  if (/^缺少包\s*/.test(msg)) {
    return msg.replace(/^缺少包\s*/, 'Missing package(s): ')
  }
  return msg
}

export function translateContextRec(raw, lang) {
  const msg = String(raw || '').trim()
  if (lang !== 'en' || !msg) return msg
  const mcpMatch = msg.match(/^当前已启用\s+(\d+)\s+台 MCP 服务/)
  if (mcpMatch) return `${mcpMatch[1]} MCP server(s) enabled; disabling low-frequency servers reduces per-turn tool schema tokens.`
  const skMatch = msg.match(/^共有\s+(\d+)\s+个技能对模型可见/)
  if (skMatch) return `${skMatch[1]} skill(s) are currently model-visible; switch low-frequency user skills to manual / slash-command only.`
  const kbMatch = msg.match(/^全局常驻注入文件合计\s+(\d+)\s+KB/)
  if (kbMatch) return `Always-injected prompt files total ${kbMatch[1]} KB; trim prompt-inject.md or MEMORY.md to avoid context bloat.`
  const plMatch = msg.match(/^已启用\s+(\d+)\s+个第三方插件/)
  if (plMatch) return `${plMatch[1]} third-party plugins enabled; disable unused heavy extensions if startup feels slow.`
  if (/轻量健康区间/.test(msg)) return 'Always-injected prompts, MCP count, and skill visibility are within a healthy lightweight range.'
  return msg
}

export function translatePromptLabel(label, lang) {
  const s = String(label || '')
  if (lang !== 'en') return s
  if (s === 'prompt-inject.md (全局注入)') return 'prompt-inject.md (Global Inject)'
  if (s === 'MEMORY.md (全局长期记忆)') return 'MEMORY.md (Long-Term Memory)'
  return s.replace(/\((\d+)\s*个\)/, '($1 files)')
}

export function translateSkillSource(label, lang) {
  const s = String(label || '')
  if (lang !== 'en') return s
  return s
    .replace(/^插件\s*·\s*/, 'Plugin · ')
    .replace(/^用户输入\s*\(/, 'User (')
    .replace(/^全局\s*\(/, 'Global (')
}

export function translateDiffSummary(text, lang) {
  const s = String(text || '')
  if (lang !== 'en' || !s) return s
  return s
    .replace(/^\[已禁用\]\s*/, '[disabled] ')
    .replace('权限策略配置', 'Permission policy')
    .replace(/\((\d+)\s*行\)/, '($1 lines)')
}

export function translatePinLabel(label, lang) {
  const s = String(label || '').trim()
  if (lang !== 'en') return s
  if (s === '基线置顶') return 'Pinned baseline'
  return s
}

export function translateSnapshotReason(reason, lang) {
  const s = String(reason || '').trim()
  if (lang !== 'en' || !s) return s
  return s
    .replace(/^(web|desktop)\s+手动备份$/, '$1 manual backup')
    .replace(/^(web|desktop)\s+总览快捷备份$/, '$1 quick backup')
    .replace(/^微调\s+(\S+)\s+路由参数前自动快照$/, 'Auto-snapshot before tuning $1 route')
    .replace(/^切换模型\s+(\S+)\s+前自动快照$/, 'Auto-snapshot before toggling model $1')
    .replace(/^切换场景「(.+?)」\([^)]+\)\s*前自动快照$/, 'Auto-snapshot before switching scene "$1"')
    .replace(/^导入脱敏蓝图前自动快照$/, 'Auto-snapshot before importing blueprint')
}

export function translateContractOp(op, lang) {
  const ZH = {
    'scene-apply': '应用工作场景',
    'toggle-entry': '插件 / MCP 开关',
    'mcp-timeout': 'MCP 超时调整',
    'routing-toggle-model': '模型启停',
    'routing-tune': '路由参数微调',
    'snapshot-restore': '快照还原',
    'storage-recycle': '存储可逆回收',
    'repair-links': '修复断链',
  }
  const EN = {
    'scene-apply': 'Apply Scene',
    'toggle-entry': 'Toggle Plugin/MCP',
    'mcp-timeout': 'Tune MCP Timeout',
    'routing-toggle-model': 'Toggle Model',
    'routing-tune': 'Tune Route',
    'snapshot-restore': 'Restore Snapshot',
    'storage-recycle': 'Recycle Storage',
    'repair-links': 'Repair Symlinks',
  }
  return (lang === 'en' ? EN : ZH)[op] || op
}

export function translateContractPlanStatus(st, lang) {
  const ZH = { pending: '待审批', executed: '已执行', cancelled: '已取消', expired: '已过期', failed: '失败' }
  const EN = { pending: 'Pending', executed: 'Executed', cancelled: 'Cancelled', expired: 'Expired', failed: 'Failed' }
  return (lang === 'en' ? EN : ZH)[st] || st
}

export function translateTicketCategory(cat, lang) {
  const ZH = {
    'process-unlock': '解锁占用进程',
    'cold-package-op': '冷安装 / 卸载包',
    'vault-dpapi': 'DPAPI 凭据保险箱',
    'runtime-upgrade': '运行时升级',
    'host-restart': '重启宿主生效',
  }
  const EN = {
    'process-unlock': 'Unlock Busy Process',
    'cold-package-op': 'Cold Package Install',
    'vault-dpapi': 'DPAPI Credential Vault',
    'runtime-upgrade': 'Runtime Upgrade',
    'host-restart': 'Host Restart',
  }
  return (lang === 'en' ? EN : ZH)[cat] || cat
}

export function translateTicketStatus(st, lang) {
  const ZH = { open: '待处理', acknowledged: '已确认', resolved: '已解决', dismissed: '已忽略' }
  const EN = { open: 'Open', acknowledged: 'Acknowledged', resolved: 'Resolved', dismissed: 'Dismissed' }
  return (lang === 'en' ? EN : ZH)[st] || st
}

export function translateTicketPriority(pri, lang) {
  const ZH = { high: '高', normal: '普通', low: '低' }
  const EN = { high: 'High', normal: 'Normal', low: 'Low' }
  return (lang === 'en' ? EN : ZH)[pri] || pri
}

export function translatePosture(posture, t) {
  if (posture === 'hardened') return t.postureHardened
  if (posture === 'permissive') return t.posturePermissive
  if (posture === 'review-needed') return t.postureReviewNeeded
  return t.postureBalanced
}

export function translateSeverity(sev, t) {
  const s = String(sev || '').toLowerCase()
  if (s === 'error') return t.routingHealthError
  if (s === 'high') return t.sevHigh
  if (s === 'warn') return t.sevWarn
  if (s === 'pass') return t.sevPass
  return t.sevInfo
}

export function translateCategory(cat, t) {
  const c = String(cat || '').toLowerCase()
  if (c === 'permissions') return t.catPermissions
  if (c === 'developer') return t.catDeveloper
  if (c === 'network') return t.catNetwork
  if (c === 'credentials') return t.catCredentials
  return cat
}

export function translateSectionName(sec, t) {
  if (sec === 'llm-providers' || sec === 'providers') return t.secProviders
  if (sec === 'mcp-servers') return t.secMcp
  if (sec === 'permissions') return t.secPermissions
  if (sec === 'skills') return t.secSkills
  return sec
}

export function translateSafetyLevel(lv, t) {
  if (lv === 'safe') return t.safetySafe
  if (lv === 'protected') return t.safetyProtected
  return t.safetyCaution
}

export function translateBucketLabel(b, lang) {
  if (lang !== 'en') return b.label
  const EN_BUCKETS = {
    cache: 'Local Cache (cache)',
    'profile-bak': 'Profile Backups (*.bak*)',
    attachments: 'Chat Attachments (attachments)',
    'sessions-offline': 'Offline Sessions (sessions-offline)',
    sessions: 'Chat Sessions (sessions)',
    'rewind-snapshots': 'Rewind Snapshots (rewind-snapshots)',
    'undo-snapshots': 'Undo Snapshots (undo-snapshots)',
    'guard-snapshots': 'Guard Config Snapshots (guard-snapshots)',
    'dsh-runtimes': 'Managed Runtimes (dsh-runtimes)',
    'guard-recycle': 'Guard Recycle Bin (guard-recycle)',
  }
  return EN_BUCKETS[b.id] || b.label
}

export function translateReasoningOpt(lv, lang) {
  if (lang === 'en') {
    const EN_MAP = {
      off: 'off (Disabled)',
      minimal: 'minimal (Minimal)',
      low: 'low (Light)',
      medium: 'medium (Balanced)',
      high: 'high (Deep)',
      xhigh: 'xhigh (Extra Deep)',
      max: 'max (Maximum)',
    }
    return EN_MAP[lv] || lv
  }
  const ZH_MAP = {
    off: 'off · 关闭思考',
    minimal: 'minimal · 极简思考',
    low: 'low · 轻度思考',
    medium: 'medium · 均衡思考',
    high: 'high · 深度思考',
    xhigh: 'xhigh · 超深度思考',
    max: 'max · 极限思考',
  }
  return ZH_MAP[lv] || lv
}

export function translateCacheOpt(cv, lang) {
  if (lang === 'en') {
    const EN_MAP = { none: 'none (No Cache)', short: 'short (Short TTL)', long: 'long (Long TTL)' }
    return EN_MAP[cv] || cv
  }
  const ZH_MAP = { none: 'none · 不缓存', short: 'short · 短时缓存', long: 'long · 长时缓存' }
  return ZH_MAP[cv] || cv
}

export function translateRoutingCheck(c, prov, lang) {
  if (lang !== 'en') {
    return `${c.message}${c.suggestion ? ` — ${c.suggestion}` : ''}`
  }
  const EN_MSG = {
    removed_fields: 'Contains removed legacy fields (provider / maxRetries / maxRetryDelayMs) — migrate to @deepseek-ai/dsh-llm-retry',
    inline_api_key: 'Inline plaintext apiKey detected — move to .credentials.yaml via Set Key and reference apiKeyEnv',
    missing_protocol: 'Custom provider is missing a wire protocol (api)',
    unknown_protocol: `Unrecognized wire protocol "${prov.api || ''}"`,
    missing_base_url: 'Custom route is missing baseURL',
    invalid_url_scheme: 'Unsupported URL scheme — use https:// or loopback http://',
    insecure_http_url: 'Remote endpoint uses unencrypted http:// — upgrade to HTTPS to protect traffic and keys',
    anthropic_v1_suffix: 'Anthropic baseURL includes trailing /v1 or /v1/messages — remove the suffix so requests do not double-prefix',
    openai_completions_suffix: 'OpenAI completions baseURL ends with /chat/completions — keep only up to /v1',
    openai_responses_suffix: 'OpenAI responses baseURL ends with /responses — keep only up to /v1',
    google_genai_openai_path: 'Gemini native protocol points to an OpenAI-compatible path — verify protocol vs endpoint',
    openai_missing_v1: 'OpenAI-compatible baseURL has no /v1 path segment — add /v1 if requests return 404',
    trailing_slash: 'baseURL has a trailing slash "/" — remove it to prevent double slashes',
    invalid_base_url: 'Invalid baseURL format — check scheme and hostname',
    missing_credential_key: `Credential key ${prov.apiKeyEnv || ''} is not configured — click Set Key below to save it one-way`,
    no_api_key_env: 'No apiKeyEnv configured (relies on ambient env or OAuth login)',
    duplicate_model_ids: 'Duplicate active model IDs found — clean up duplicate entries',
    no_active_models: 'No active models configured — keep at least 1 active model for this provider',
    invalid_reasoning: 'reasoning is outside supported enum values',
    invalid_cache_retention: 'cacheRetention is outside supported enum values',
    long_cache_disabled_in_compat: 'cacheRetention is "long" while compat.supportsLongCacheRetention is false',
  }
  return EN_MSG[c.code] || `${c.message}${c.suggestion ? ` — ${c.suggestion}` : ''}`
}

export function translateBaselineCheck(ch, lang) {
  if (lang !== 'en') return { message: ch.message, suggestion: ch.suggestion || '' }
  const p = ch.profile || 'profile'
  const EN_BASE = {
    default_permissions: [`${p} uses default host permission presets`, ''],
    perm_full_access_never: [`${p} defaults to danger-full-access + approval: never`, 'Switch to workspace-write + approval: ask for daily protection'],
    perm_permissive: [`${p} uses a permissive preset`, 'Consider tightening to workspace-write + ask'],
    perm_confined: [`${p} uses confined workspace permissions`, ''],
    unconfined_shell_tools: [`${p} enables shell tools (bash/pwsh) without approval prompts`, 'Enable approval: ask or confine execution'],
    developer_tools_enabled: [`${p} has developerTools: true enabled`, ''],
    debug_flags_enabled: [`${p} has debug/developerMode flags active`, ''],
    experimental_bundles: [`${p} mounts experimental @deepseek-ai bundles`, ''],
    non_registry_deps: [`${p} uses local link/file/git dependencies`, 'Ensure target paths or repos exist when migrating machines'],
    webserver_bind_all: [`${p} webServer binds to 0.0.0.0 (all interfaces)`, 'Bind to 127.0.0.1 unless remote LAN access is intended'],
    non_loopback_trusted_hosts: [`${p} client-connection lists non-loopback trustedHosts`, ''],
    remote_mcp_endpoints: [`${p} enables remote HTTP/SSE MCP server(s)`, 'Verify remote MCP endpoints are trusted and encrypted'],
    external_bridges_active: [`${p} has external webhook/relay/bridge extensions active`, ''],
    inline_provider_apikey: [`${p} has inline plaintext apiKey in provider config`, 'Move secrets into .credentials.yaml and use apiKeyEnv'],
    http_provider_endpoints: [`${p} has remote provider endpoint(s) using plain http://`, 'Upgrade remote gateways to HTTPS'],
    creds_missing: ['.credentials.yaml is not initialized yet', 'Save any API key in the Models tab to initialize it'],
    creds_present: ['.credentials.yaml is initialized with protected OAuth preservation', ''],
    creds_loose_mode: ['.credentials.yaml file permissions are broader than 0600', 'Tighten file mode to 0600'],
    creds_bak_files: ['Historical .credentials.yaml.bak* backup files exist (skipped by cleanup)', 'Archive or remove old backups manually if no longer needed'],
  }
  const pair = EN_BASE[ch.code]
  if (pair) return { message: pair[0], suggestion: pair[1] }
  return { message: ch.message, suggestion: ch.suggestion || '' }
}

export function translateLogSuggestion(s, lang) {
  if (lang !== 'en' || !s) return s
  if (/dsh\.bundle/i.test(s)) return 'Check dependency alignment in the Overview tab.'
  if (/adapter|LlmError/i.test(s) || /适配器/.test(s)) return 'Check provider routing in the Models tab or restore a healthy snapshot.'
  if (/MCP/i.test(s)) return 'Run Local MCP Probe in the Ext tab or increase the server timeout.'
  if (/断链/.test(s)) return 'Run Broken Link Repair in the Overview tab and verify workspace paths.'
  if (/密钥|401|403/.test(s)) return 'Update the API key via Set Key in the Models tab and restart DSH.'
  if (/快照/.test(s)) return 'Verify YAML syntax or restore the latest healthy snapshot in the Snaps tab.'
  if (/权限|冲突/.test(s)) return 'Check directory permissions or avoid concurrent writes.'
  return 'Switch to Safe Mode in Ext tab or check recent audit logs to isolate the cause.'
}

export function translateSceneMeta(sc, lang) {
  if (lang !== 'en' || !sc.builtin) return { name: sc.name, description: sc.description }
  const EN_SCENES = {
    'lean-coding': ['Lean Coding', 'Keeps core runtime, essential coding MCPs, and lightweight skills for fast startup.'],
    'creative-full': ['Creative Full', 'Enables all installed third-party extensions, MCP tools, and visible skills.'],
    'safe-mode': ['Safe Mode', 'Disables non-core extensions and MCP servers for minimal troubleshooting.'],
  }
  const hit = EN_SCENES[sc.id]
  return hit ? { name: hit[0], description: hit[1] } : { name: sc.name, description: sc.description }
}

