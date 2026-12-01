import fs from 'node:fs';
import path from 'node:path';
import {
  appendAuditEntry,
  atomicWriteText,
  detectActiveProfile,
  normalizeProfileTarget,
} from './governance.mjs';
import {
  createSnapshot,
  inspectCredentialKeysMasked,
  quoteYamlId,
  splitKeyValue,
  stripYamlComment,
  unquoteYamlScalar,
} from './inspector.mjs';

export const SUPPORTED_PROTOCOLS = Object.freeze([
  'openai-completions',
  'openai-responses',
  'anthropic-messages',
  'google-generative-ai',
  'azure-openai-responses',
  'openai-codex-responses',
  'bedrock-converse-stream',
]);

export const THINKING_LEVELS = Object.freeze([
  'off',
  'minimal',
  'low',
  'medium',
  'high',
  'xhigh',
  'max',
]);

export const CACHE_RETENTION_VALUES = Object.freeze(['none', 'short', 'long']);
export const DISABLED_MODEL_TAG = '# [dsh-guard:disabled] ';

const BUILTIN_CATALOG_PROVIDERS = new Set([
  'deepseek',
  'openai',
  'anthropic',
  'google',
  'openrouter',
  'groq',
  'xai',
  'mistral',
  'cerebras',
  'bedrock',
  'azure-openai-responses',
  'openai-codex',
  'google-vertex',
  'google-antigravity',
  'google-gemini-cli',
]);

const DISABLED_LINE_RE = /^(\s*)#\s*\[dsh-guard:disabled\](?: (.*)|$)$/;
const ENV_REF_RE = /\$\{env:([A-Z0-9_]+)\}/gi;
const SAFE_KEY_ID_RE = /^[A-Za-z0-9._/@:+-]{1,120}$/;

function safeReadText(filePath) {
  try {
    return fs.existsSync(filePath) ? fs.readFileSync(filePath, 'utf8') : null;
  } catch {
    return null;
  }
}

function getIndent(line) {
  return line.length - line.trimStart().length;
}

function isLoopbackUrl(urlObj) {
  const host = String(urlObj?.hostname || '').toLowerCase();
  return host === '127.0.0.1' || host === 'localhost' || host === '::1' || host === '[::1]';
}

export function sanitizeUrlForDisplay(rawUrl) {
  const raw = String(rawUrl || '').trim();
  if (!raw) return '';
  try {
    const parsed = new URL(raw);
    if (parsed.username || parsed.password) {
      parsed.username = '';
      parsed.password = '';
    }
    for (const key of Array.from(parsed.searchParams.keys())) {
      if (/(?:key|token|secret|auth|password|sig)/i.test(key)) {
        parsed.searchParams.set(key, '<REDACTED>');
      }
    }
    return parsed.toString().replace(/%3CREDACTED%3E/g, '<REDACTED>');
  } catch {
    return raw
      .replace(/\/\/[^/@\s]+@/g, '//')
      .replace(/([?&](?:api_?key|key|token|secret|auth|password)=)[^&\s]+/gi, '$1<REDACTED>');
  }
}

function stripDisabledMarker(line) {
  const m = line.match(DISABLED_LINE_RE);
  if (!m) return { tagged: false, line };
  return { tagged: true, line: `${m[1]}${m[2] ?? ''}` };
}

function collectEnvRefsFromText(text, outSet) {
  if (!text) return;
  let m;
  ENV_REF_RE.lastIndex = 0;
  while ((m = ENV_REF_RE.exec(text)) !== null) {
    if (m[1]) outSet.add(m[1]);
  }
}

function parseBoolScalar(raw) {
  const bare = unquoteYamlScalar(String(raw || '').replace(/^!![a-z]+\s+/i, '').trim()).toLowerCase();
  if (bare === 'true') return true;
  if (bare === 'false') return false;
  return null;
}

function findBlockRangeEnd(lines, startLine, minIndentExclusive) {
  let end = startLine;
  for (let i = startLine + 1; i < lines.length; i += 1) {
    const clean = stripYamlComment(lines[i]);
    if (!clean.trim()) continue;
    const ind = getIndent(clean);
    if (ind <= minIndentExclusive) break;
    end = i;
  }
  return end;
}

function parseModelItems(lines, modelsKeyLineIdx, modelsIndent, providerEndLine) {
  const items = [];
  let i = modelsKeyLineIdx + 1;
  let itemIndent = null;

  // Locate first model item (active or commented-out) to infer itemIndent
  while (i <= providerEndLine) {
    const raw = lines[i];
    const stripped = stripDisabledMarker(raw);
    const effective = stripped.line;
    const clean = stripYamlComment(effective);
    if (!clean.trim()) {
      i += 1;
      continue;
    }
    const ind = getIndent(clean);
    const trimmed = clean.trimStart();
    if (ind < modelsIndent) break;
    if (ind === modelsIndent && !(trimmed === '-' || trimmed.startsWith('- '))) {
      break;
    }
    if (trimmed === '-' || trimmed.startsWith('- ')) {
      itemIndent = ind;
      break;
    }
    break;
  }

  if (itemIndent === null) {
    return { modelsEndLine: modelsKeyLineIdx, itemIndent: modelsIndent + 2, items: [] };
  }

  let modelsEndLine = modelsKeyLineIdx;
  let current = null;

  const flushCurrent = (endLine) => {
    if (!current) return;
    current.lineRange = [current.startLine, endLine];
    if (current.id) items.push(current);
    current = null;
  };

  for (let idx = i; idx <= providerEndLine; idx += 1) {
    const raw = lines[idx];
    const stripped = stripDisabledMarker(raw);
    const effective = stripped.line;
    const clean = stripYamlComment(effective);
    if (!clean.trim()) continue;

    const ind = getIndent(clean);
    const trimmed = clean.trimStart();

    if (ind < itemIndent) {
      flushCurrent(modelsEndLine);
      break;
    }
    if (ind === itemIndent && !(trimmed === '-' || trimmed.startsWith('- '))) {
      flushCurrent(modelsEndLine);
      break;
    }

    modelsEndLine = idx;

    if (ind === itemIndent && (trimmed === '-' || trimmed.startsWith('- '))) {
      flushCurrent(idx - 1);
      // Trim trailing blank lines inside previous item range
      if (items.length > 0) {
        const prev = items[items.length - 1];
        while (prev.lineRange[1] > prev.lineRange[0] && !lines[prev.lineRange[1]].trim()) {
          prev.lineRange[1] -= 1;
        }
      }
      current = {
        id: '',
        name: '',
        disabled: stripped.tagged,
        commentedOut: stripped.tagged,
        input: [],
        contextWindow: null,
        maxTokens: null,
        reasoningEfforts: null,
        reasoningEffortLevels: [],
        startLine: idx,
        itemIndent,
        inInputList: false,
        inputIndent: -1,
        inEfforts: false,
        effortsIndent: -1,
      };
      const afterDash = trimmed === '-' ? '' : trimmed.slice(2).trimStart();
      if (afterDash) {
        const kv = splitKeyValue(afterDash);
        if (kv) {
          if (kv.key === 'id') current.id = unquoteYamlScalar(kv.val);
          else if (kv.key === 'name') current.name = unquoteYamlScalar(kv.val);
          else if (kv.key === 'disabled') {
            const b = parseBoolScalar(kv.val);
            if (b !== null) current.disabled = b || current.commentedOut;
          }
        } else {
          current.id = unquoteYamlScalar(afterDash);
        }
      }
      continue;
    }

    if (!current) continue;
    if (stripped.tagged) {
      current.disabled = true;
      current.commentedOut = true;
    }

    if (current.inInputList) {
      if (ind < current.inputIndent || (ind === current.inputIndent && !trimmed.startsWith('-'))) {
        current.inInputList = false;
      } else if (trimmed.startsWith('- ')) {
        const mod = unquoteYamlScalar(trimmed.slice(2).trim());
        if (mod && !current.input.includes(mod)) current.input.push(mod);
        continue;
      }
    }

    if (current.inEfforts) {
      if (ind <= current.effortsIndent) {
        current.inEfforts = false;
      } else {
        const ekv = splitKeyValue(trimmed);
        if (ekv && ekv.key && !current.reasoningEffortLevels.includes(ekv.key)) {
          current.reasoningEffortLevels.push(ekv.key);
        }
        continue;
      }
    }

    const kv = splitKeyValue(trimmed);
    if (!kv) continue;
    if (kv.key === 'id' && !current.id) {
      current.id = unquoteYamlScalar(kv.val);
    } else if (kv.key === 'name') {
      current.name = unquoteYamlScalar(kv.val);
    } else if (kv.key === 'disabled') {
      const b = parseBoolScalar(kv.val);
      if (b !== null) current.disabled = b || current.commentedOut;
    } else if (kv.key === 'contextWindow') {
      const n = Number(unquoteYamlScalar(kv.val));
      if (Number.isFinite(n) && n > 0) current.contextWindow = Math.round(n);
    } else if (kv.key === 'maxTokens') {
      const n = Number(unquoteYamlScalar(kv.val));
      if (Number.isFinite(n) && n > 0) current.maxTokens = Math.round(n);
    } else if (kv.key === 'input') {
      if (kv.val.startsWith('[') && kv.val.endsWith(']')) {
        const parts = kv.val
          .slice(1, -1)
          .split(',')
          .map((s) => unquoteYamlScalar(s))
          .filter(Boolean);
        current.input.push(...parts);
      } else if (!kv.val) {
        current.inInputList = true;
        current.inputIndent = ind;
      }
    } else if (kv.key === 'reasoningEfforts') {
      const bare = unquoteYamlScalar(kv.val).toLowerCase();
      if (bare === 'false') {
        current.reasoningEfforts = false;
        current.reasoningEffortLevels = [];
      } else if (!kv.val) {
        current.reasoningEfforts = true;
        current.inEfforts = true;
        current.effortsIndent = ind;
      }
    }
  }

  flushCurrent(modelsEndLine);
  return { modelsEndLine, itemIndent, items };
}

/**
 * Lossless line-aware parser for the `llm-pi-ai` block inside `cordis.patch.yml` / `cordis.yml`.
 * Supports both `+2` and same-indent `models:` sequences as well as `# [dsh-guard:disabled]` blocks.
 */
export function parsePiAiRoutingDoc(rawText) {
  const lines = rawText ? rawText.replace(/\r\n/g, '\n').split('\n') : [];
  let llmNodeStart = -1;
  let llmNodeEnd = -1;
  let llmItemIndent = 0;

  for (let i = 0; i < lines.length; i += 1) {
    const clean = stripYamlComment(lines[i]);
    if (!clean.trim()) continue;
    const ind = getIndent(clean);
    const trimmed = clean.trimStart();
    if (!(trimmed === '-' || trimmed.startsWith('- '))) continue;

    const afterDash = trimmed === '-' ? '' : trimmed.slice(2).trimStart();
    const kv = splitKeyValue(afterDash);
    const itemEnd = findBlockRangeEnd(lines, i, ind);
    let nodeId = kv && kv.key === 'id' ? unquoteYamlScalar(kv.val) : '';
    let nodeName = kv && kv.key === 'name' ? unquoteYamlScalar(kv.val) : '';

    if (!nodeId || !nodeName) {
      for (let j = i + 1; j <= itemEnd; j += 1) {
        const subClean = stripYamlComment(lines[j]);
        if (!subClean.trim()) continue;
        if (getIndent(subClean) !== ind + 2) continue;
        const skv = splitKeyValue(subClean.trimStart());
        if (!skv) continue;
        if (skv.key === 'id' && !nodeId) nodeId = unquoteYamlScalar(skv.val);
        if (skv.key === 'name' && !nodeName) nodeName = unquoteYamlScalar(skv.val);
      }
    }

    if (
      nodeId === 'llm-pi-ai' ||
      nodeName === '@deepseek-ai/dsh-llm-pi-ai' ||
      nodeName === 'llm-pi-ai'
    ) {
      llmNodeStart = i;
      llmNodeEnd = itemEnd;
      llmItemIndent = ind;
      break;
    }
  }

  if (llmNodeStart === -1) {
    return { found: false, lines, providersLineIdx: -1, providersIndent: -1, providers: [] };
  }

  let providersLineIdx = -1;
  let providersIndent = -1;
  for (let i = llmNodeStart + 1; i <= llmNodeEnd; i += 1) {
    const clean = stripYamlComment(lines[i]);
    if (!clean.trim()) continue;
    const ind = getIndent(clean);
    if (ind <= llmItemIndent) break;
    const kv = splitKeyValue(clean.trimStart());
    if (kv && kv.key === 'providers') {
      providersLineIdx = i;
      providersIndent = ind;
      break;
    }
  }

  if (providersLineIdx === -1) {
    return { found: true, lines, llmNodeStart, llmNodeEnd, providersLineIdx: -1, providersIndent: -1, providers: [] };
  }

  const providersEnd = findBlockRangeEnd(lines, providersLineIdx, providersIndent);
  let providerKeyIndent = -1;
  for (let i = providersLineIdx + 1; i <= providersEnd; i += 1) {
    const clean = stripYamlComment(lines[i]);
    if (!clean.trim()) continue;
    const ind = getIndent(clean);
    if (ind > providersIndent && !clean.trimStart().startsWith('-')) {
      providerKeyIndent = ind;
      break;
    }
  }

  if (providerKeyIndent === -1) {
    return { found: true, lines, llmNodeStart, llmNodeEnd, providersLineIdx, providersIndent, providers: [] };
  }

  const providerStarts = [];
  for (let i = providersLineIdx + 1; i <= providersEnd; i += 1) {
    const clean = stripYamlComment(lines[i]);
    if (!clean.trim()) continue;
    const ind = getIndent(clean);
    if (ind === providerKeyIndent && !clean.trimStart().startsWith('-')) {
      const kv = splitKeyValue(clean.trimStart());
      if (kv && kv.key) providerStarts.push({ id: kv.key, startLine: i });
    }
  }

  const providers = [];
  for (let pIdx = 0; pIdx < providerStarts.length; pIdx += 1) {
    const { id: providerId, startLine } = providerStarts[pIdx];
    let endLine = pIdx + 1 < providerStarts.length ? providerStarts[pIdx + 1].startLine - 1 : providersEnd;
    while (endLine > startLine && !lines[endLine].trim()) endLine -= 1;

    let propIndent = providerKeyIndent + 2;
    for (let i = startLine + 1; i <= endLine; i += 1) {
      const clean = stripYamlComment(lines[i]);
      if (!clean.trim()) continue;
      const ind = getIndent(clean);
      if (ind > providerKeyIndent && !clean.trimStart().startsWith('-')) {
        propIndent = ind;
        break;
      }
    }

    const prov = {
      id: providerId,
      displayName: providerId,
      api: '',
      baseURL: '',
      apiKeyEnv: '',
      reasoning: '',
      reasoningLineIdx: -1,
      cacheRetention: '',
      cacheRetentionLineIdx: -1,
      modelsLineIdx: -1,
      modelsPropVal: '',
      compatLineIdx: -1,
      compat: {},
      hasInlineApiKey: false,
      removedFields: [],
      models: [],
      modelItemIndent: propIndent + 2,
      startLine,
      endLine,
      propIndent,
      lastPropEndLine: startLine,
    };

    let inCompat = false;
    let compatIndent = -1;

    for (let i = startLine + 1; i <= endLine; i += 1) {
      const raw = lines[i];
      const stripped = stripDisabledMarker(raw);
      const clean = stripYamlComment(stripped.line);
      if (!clean.trim()) continue;
      const ind = getIndent(clean);
      const trimmed = clean.trimStart();

      if (inCompat && ind <= compatIndent) inCompat = false;

      if (inCompat && ind > compatIndent && !trimmed.startsWith('-')) {
        const ckv = splitKeyValue(trimmed);
        if (ckv && ckv.key) {
          const b = parseBoolScalar(ckv.val);
          prov.compat[ckv.key] = b !== null ? b : unquoteYamlScalar(ckv.val);
        }
        prov.lastPropEndLine = i;
        continue;
      }

      if (ind !== propIndent || trimmed.startsWith('-')) {
        prov.lastPropEndLine = i;
        continue;
      }

      const kv = splitKeyValue(trimmed);
      if (!kv) continue;
      prov.lastPropEndLine = i;

      if (kv.key === 'displayName') prov.displayName = unquoteYamlScalar(kv.val) || providerId;
      else if (kv.key === 'api') prov.api = unquoteYamlScalar(kv.val);
      else if (kv.key === 'baseURL' || kv.key === 'baseUrl' || kv.key === 'url') {
        prov.baseURL = unquoteYamlScalar(kv.val);
      } else if (kv.key === 'apiKeyEnv') {
        prov.apiKeyEnv = unquoteYamlScalar(kv.val);
      } else if (kv.key === 'apiKey') {
        // Security invariant: never store literal secret value; record boolean presence only.
        if (kv.val && kv.val !== '""' && kv.val !== "''") {
          prov.hasInlineApiKey = true;
        }
      } else if (kv.key === 'provider' || kv.key === 'maxRetries' || kv.key === 'maxRetryDelayMs') {
        if (!prov.removedFields.includes(kv.key)) prov.removedFields.push(kv.key);
      } else if (kv.key === 'reasoning') {
        prov.reasoning = unquoteYamlScalar(kv.val);
        prov.reasoningLineIdx = i;
      } else if (kv.key === 'cacheRetention') {
        prov.cacheRetention = unquoteYamlScalar(kv.val);
        prov.cacheRetentionLineIdx = i;
      } else if (kv.key === 'compat') {
        prov.compatLineIdx = i;
        if (!kv.val) {
          inCompat = true;
          compatIndent = ind;
        }
      } else if (kv.key === 'models') {
        prov.modelsLineIdx = i;
        prov.modelsPropVal = kv.val;
        if (!kv.val) {
          const parsedModels = parseModelItems(lines, i, ind, endLine);
          prov.models = parsedModels.items;
          prov.modelItemIndent = parsedModels.itemIndent;
          if (parsedModels.modelsEndLine > i) {
            i = parsedModels.modelsEndLine;
            prov.lastPropEndLine = i;
          }
        }
      }
    }

    providers.push(prov);
  }

  return {
    found: true,
    lines,
    llmNodeStart,
    llmNodeEnd,
    providersLineIdx,
    providersIndent,
    providers,
  };
}

function evaluateProviderChecks(prov, readyKeySet) {
  const checks = [];
  const addCheck = (severity, code, message, suggestion = '') => {
    checks.push({ severity, code, message, suggestion });
  };

  if (prov.removedFields.length > 0) {
    addCheck(
      'error',
      'removed_fields',
      `包含已移除字段: ${prov.removedFields.join(', ')}`,
      '请移除旧版字段（provider / maxRetries / maxRetryDelayMs），改用 @deepseek-ai/dsh-llm-retry',
    );
  }

  if (prov.hasInlineApiKey) {
    addCheck(
      'error',
      'inline_api_key',
      '检测到内联明文 apiKey 配置',
      '请改用 apiKeyEnv 引用并通过「凭据盲写」存入 .credentials.yaml',
    );
  }

  const effectiveApi = prov.api || (BUILTIN_CATALOG_PROVIDERS.has(prov.id) ? 'catalog-default' : '');
  if (!prov.api && !BUILTIN_CATALOG_PROVIDERS.has(prov.id)) {
    addCheck(
      'warn',
      'missing_protocol',
      '非内置目录提供商未声明 wire protocol (api)',
      `建议显式指定 api（如 ${SUPPORTED_PROTOCOLS.slice(0, 3).join(' / ')}）`,
    );
  } else if (prov.api && !SUPPORTED_PROTOCOLS.includes(prov.api)) {
    addCheck(
      'warn',
      'unknown_protocol',
      `非常规协议标识 "${prov.api}"`,
      `标准协议为: ${SUPPORTED_PROTOCOLS.join(', ')}`,
    );
  }

  let parsedUrl = null;
  if (!prov.baseURL && !BUILTIN_CATALOG_PROVIDERS.has(prov.id)) {
    addCheck(
      'warn',
      'missing_base_url',
      '自定义路由未配置 baseURL',
      '请补充服务端点 URL（或确认属于官方内置目录）',
    );
  } else if (prov.baseURL) {
    try {
      parsedUrl = new URL(prov.baseURL);
      if (parsedUrl.protocol !== 'https:' && parsedUrl.protocol !== 'http:') {
        addCheck('error', 'invalid_url_scheme', `不支持的 URL 协议: ${parsedUrl.protocol}`, '请使用 https:// 或回环 http://');
      } else if (parsedUrl.protocol === 'http:' && !isLoopbackUrl(parsedUrl)) {
        addCheck(
          'warn',
          'insecure_http_url',
          '远程服务地址正在使用未加密的 http://（非本机地址）',
          '远程模型中转建议升级为 HTTPS，防止请求内容和密钥在网络中裸奔',
        );
      }

      const pathname = parsedUrl.pathname.replace(/\/+$/, '') || '/';
      const lowerPath = pathname.toLowerCase();

      if (prov.api === 'anthropic-messages' && (/\/v1$/i.test(lowerPath) || /\/v1\/messages$/i.test(lowerPath))) {
        addCheck(
          'warn',
          'anthropic_v1_suffix',
          `Anthropic 协议地址末尾多写了 ${pathname}`,
          '系统会自动补全请求路径，地址栏通常只填到域名或网关前缀即可（去掉末尾 /v1）',
        );
      } else if (prov.api === 'openai-completions' && /\/chat\/completions$/i.test(lowerPath)) {
        addCheck(
          'warn',
          'openai_completions_suffix',
          'OpenAI 协议地址末尾多写了 /chat/completions',
          '建议去掉末尾 /chat/completions（通常保留到 /v1 即可）',
        );
      } else if (prov.api === 'openai-responses' && /\/responses$/i.test(lowerPath)) {
        addCheck(
          'warn',
          'openai_responses_suffix',
          'OpenAI Responses 地址末尾多写了 /responses',
          '建议去掉末尾 /responses（通常保留到 /v1 即可）',
        );
      } else if (prov.api === 'google-generative-ai' && (/\/chat\/completions$/i.test(lowerPath) || /\/openai$/i.test(lowerPath))) {
        addCheck(
          'warn',
          'google_genai_openai_path',
          'Gemini 原生协议疑似填成了 OpenAI 兼容路径',
          '请确认这个中转站应选 openai-completions 协议还是原生 Gemini 地址',
        );
      } else if (
        (prov.api === 'openai-completions' || prov.api === 'openai-responses') &&
        pathname === '/' &&
        !isLoopbackUrl(parsedUrl)
      ) {
        addCheck(
          'info',
          'openai_missing_v1',
          'OpenAI 协议地址未包含 /v1 路径段',
          '如果调用模型时遇到 404 报错，可尝试在地址末尾加上 /v1',
        );
      }

      if (parsedUrl.pathname.length > 1 && /\/$/.test(parsedUrl.pathname)) {
        addCheck('info', 'trailing_slash', '服务地址末尾多了一个斜杠 /', '建议去掉末尾的 /，以免部分网关拼接地址出错');
      }
    } catch {
      addCheck('error', 'invalid_base_url', '服务地址 (baseURL) 格式不合法', '请检查是否漏写了 https:// 或存在非法字符');
    }
  }

  const keyConfigured = prov.apiKeyEnv
    ? readyKeySet.has(prov.apiKeyEnv) || Boolean(process.env[prov.apiKeyEnv])
    : false;
  if (prov.apiKeyEnv && !keyConfigured) {
    addCheck(
      'error',
      'missing_credential_key',
      `所需的凭据键 ${prov.apiKeyEnv} 尚未写入`,
      '请直接点击下方「设置密钥」按钮单向写入（不会回显明文）',
    );
  } else if (!prov.apiKeyEnv && (!parsedUrl || !isLoopbackUrl(parsedUrl))) {
    addCheck(
      'info',
      'no_api_key_env',
      '未绑定凭据环境变量 (apiKeyEnv)，将依赖内置环境或账号登录',
      '如果是第三方中转站，建议绑定 apiKeyEnv 并把密钥存入凭据库',
    );
  }

  const activeModels = prov.models.filter((m) => !m.disabled);
  const disabledModels = prov.models.filter((m) => m.disabled);
  const seenIds = new Set();
  const dupIds = [];
  for (const m of activeModels) {
    if (seenIds.has(m.id)) dupIds.push(m.id);
    seenIds.add(m.id);
  }
  if (dupIds.length > 0) {
    addCheck('warn', 'duplicate_model_ids', `存在重复模型 ID: ${dupIds.join(', ')}`, '建议清理重复模型项');
  }
  if (prov.modelsLineIdx !== -1 && (prov.modelsPropVal === '[]' || activeModels.length === 0)) {
    addCheck(
      'warn',
      'no_active_models',
      'models 列表为空或所有模型均已停用',
      '请至少保持 1 个启用模型，否则该路由在模型选择器中不可用',
    );
  }

  if (prov.reasoning && !THINKING_LEVELS.includes(prov.reasoning)) {
    addCheck(
      'warn',
      'invalid_reasoning',
      `reasoning="${prov.reasoning}" 不在官方支持枚举内`,
      `有效值: ${THINKING_LEVELS.join(', ')}`,
    );
  }
  if (prov.cacheRetention && !CACHE_RETENTION_VALUES.includes(prov.cacheRetention)) {
    addCheck(
      'warn',
      'invalid_cache_retention',
      `cacheRetention="${prov.cacheRetention}" 不在官方支持枚举内`,
      `有效值: ${CACHE_RETENTION_VALUES.join(', ')}`,
    );
  }
  if (prov.cacheRetention === 'long' && prov.compat.supportsLongCacheRetention === false) {
    addCheck(
      'warn',
      'long_cache_disabled_in_compat',
      '路由配置了 cacheRetention: long，但 compat.supportsLongCacheRetention 为 false',
      '请确认网关是否支持长缓存或将 cacheRetention 调回 short',
    );
  }

  let status = 'healthy';
  if (checks.some((c) => c.severity === 'error')) status = 'error';
  else if (checks.some((c) => c.severity === 'warn')) status = 'warn';

  return {
    status,
    effectiveApi: effectiveApi || 'unknown',
    keyConfigured,
    activeModelCount: activeModels.length,
    disabledModelCount: disabledModels.length,
    checks,
  };
}

/**
 * L0 read-only model routing health matrix & keyless provider inspection.
 * Never reads or returns plaintext secrets from `.credentials.yaml`.
 */
export function inspectModelRouting(dshHome, options = {}) {
  const target = normalizeProfileTarget(options.target) || detectActiveProfile({ ctx: options.ctx, dshHome });
  const profileDir = path.join(dshHome, 'profiles', target);
  const patchPath = path.join(profileDir, 'cordis.patch.yml');
  const basePath = path.join(profileDir, 'cordis.yml');
  const patchText = safeReadText(patchPath);
  const usedPath = patchText !== null ? patchPath : basePath;
  const rawText = patchText !== null ? patchText : safeReadText(basePath);

  const maskedCreds = inspectCredentialKeysMasked(dshHome);
  const readyKeys = new Set(maskedCreds.keys.filter((k) => k.present).map((k) => k.key));

  // Scan both standard profiles for apiKeyEnv / ${env:...} references to accurately detect orphan keys
  const allReferencedKeys = new Set();
  for (const profName of ['web', 'desktop']) {
    const pText = safeReadText(path.join(dshHome, 'profiles', profName, 'cordis.patch.yml'));
    if (!pText) continue;
    collectEnvRefsFromText(pText, allReferencedKeys);
    const parsedDoc = parsePiAiRoutingDoc(pText);
    for (const pr of parsedDoc.providers) {
      if (pr.apiKeyEnv) allReferencedKeys.add(pr.apiKeyEnv);
    }
    for (const line of pText.split(/\r?\n/)) {
      const clean = stripYamlComment(line).trim();
      const kv = splitKeyValue(clean);
      if (kv && kv.key === 'apiKeyEnv' && kv.val) {
        allReferencedKeys.add(unquoteYamlScalar(kv.val));
      }
    }
  }

  const orphanCredentialKeys = maskedCreds.keys
    .filter((k) => k.present && !k.protected && !allReferencedKeys.has(k.key))
    .map((k) => ({ key: k.key, source: k.source }));

  const doc = parsePiAiRoutingDoc(rawText || '');
  const providers = doc.providers.map((prov) => {
    const evalRes = evaluateProviderChecks(prov, readyKeys);
    return {
      id: prov.id,
      displayName: prov.displayName,
      api: prov.api || '',
      effectiveApi: evalRes.effectiveApi,
      baseURL: sanitizeUrlForDisplay(prov.baseURL),
      apiKeyEnv: prov.apiKeyEnv,
      keyConfigured: evalRes.keyConfigured,
      reasoning: prov.reasoning || '',
      cacheRetention: prov.cacheRetention || '',
      hasInlineApiKey: prov.hasInlineApiKey,
      status: evalRes.status,
      checks: evalRes.checks,
      totalModels: prov.models.length,
      activeModelCount: evalRes.activeModelCount,
      disabledModelCount: evalRes.disabledModelCount,
      models: prov.models.map((m) => ({
        id: m.id,
        name: m.name || m.id,
        disabled: Boolean(m.disabled),
        commentedOut: Boolean(m.commentedOut),
        input: m.input,
        contextWindow: m.contextWindow,
        maxTokens: m.maxTokens,
        reasoningEfforts: m.reasoningEfforts === false ? false : m.reasoningEffortLevels,
      })),
    };
  });

  const summary = {
    providerCount: providers.length,
    healthyProviders: providers.filter((p) => p.status === 'healthy').length,
    warnProviders: providers.filter((p) => p.status === 'warn').length,
    errorProviders: providers.filter((p) => p.status === 'error').length,
    totalModels: providers.reduce((sum, p) => sum + p.totalModels, 0),
    activeModels: providers.reduce((sum, p) => sum + p.activeModelCount, 0),
    disabledModels: providers.reduce((sum, p) => sum + p.disabledModelCount, 0),
    orphanCredentialCount: orphanCredentialKeys.length,
  };

  const issues = [];
  for (const p of providers) {
    for (const c of p.checks) {
      if (c.severity === 'error' || c.severity === 'warn') {
        issues.push(`[${p.id}] ${c.message}`);
      }
    }
  }
  if (orphanCredentialKeys.length > 0) {
    issues.push(`发现 ${orphanCredentialKeys.length} 个未在当前配置中使用的闲置凭据键: ${orphanCredentialKeys.map((k) => k.key).join(', ')}`);
  }

  return {
    ok: true,
    target,
    patchPath: usedPath,
    patchPresent: rawText !== null,
    llmPiAiFound: doc.found,
    summary,
    providers,
    orphanCredentialKeys,
    issues,
  };
}

/**
 * L2 transactional toggle of an individual model under `llm-pi-ai.config.providers.<providerId>.models`.
 * Uses lossless in-place `# [dsh-guard:disabled] ` line comments so DSH schema validation stays 100% clean.
 */
export function toggleModelEntry(dshHome, options = {}) {
  const target = normalizeProfileTarget(options.target) || detectActiveProfile({ ctx: options.ctx, dshHome });
  const providerId = String(options.providerId || '').trim();
  const modelId = String(options.modelId || '').trim();
  const disabled = Boolean(options.disabled);
  const dryRun = options.dryRun === true;

  if (!providerId || !SAFE_KEY_ID_RE.test(providerId)) {
    return { ok: false, error: '无效的提供商 ID' };
  }
  if (!modelId || !SAFE_KEY_ID_RE.test(modelId)) {
    return { ok: false, error: '无效的模型 ID' };
  }

  const patchPath = path.join(dshHome, 'profiles', target, 'cordis.patch.yml');
  const existingText = safeReadText(patchPath);
  if (existingText === null) {
    return { ok: false, error: `未找到 ${target} 档案的 cordis.patch.yml` };
  }

  const doc = parsePiAiRoutingDoc(existingText);
  const prov = doc.providers.find((p) => p.id === providerId);
  if (!prov) {
    return { ok: false, error: `在 ${target} 中未找到提供商 ${providerId}` };
  }

  const model = prov.models.find((m) => m.id === modelId);
  if (!model) {
    return { ok: false, error: `在 ${providerId} 下未找到模型 ${modelId}` };
  }

  if (Boolean(model.disabled) === disabled) {
    return {
      ok: true,
      changed: false,
      dryRun,
      target,
      providerId,
      modelId,
      disabled,
      message: `模型 ${providerId}/${modelId} 已处于${disabled ? '停用' : '启用'}状态`,
    };
  }

  const activeCount = prov.models.filter((m) => !m.disabled).length;
  if (disabled && activeCount <= 1) {
    return {
      ok: false,
      error: `提供商 ${providerId} 至少需保留 1 个启用模型，无法停用最后一个活跃模型 ${modelId}`,
    };
  }

  if (disabled === false && !model.commentedOut) {
    return {
      ok: false,
      error: `模型 ${modelId} 并非通过注释停用，请检查其配置块`,
    };
  }

  if (dryRun) {
    return {
      ok: true,
      changed: true,
      dryRun: true,
      target,
      providerId,
      modelId,
      disabled,
      lineRange: model.lineRange,
      message: `Dry-Run: 预计在 ${target} 将 ${providerId}/${modelId} ${disabled ? '原位注释停用' : '取消注释启用'}`,
    };
  }

  const preSnap = createSnapshot(
    dshHome,
    target,
    'auto-routing',
    `${disabled ? '停用' : '启用'}模型 ${providerId}/${modelId} 前自动快照`,
  );

  const rawLines = existingText.replace(/\r\n/g, '\n').split('\n');
  const [startIdx, endIdx] = model.lineRange;
  for (let i = startIdx; i <= Math.min(endIdx, rawLines.length - 1); i += 1) {
    const line = rawLines[i];
    if (!line.trim()) continue;
    if (disabled) {
      if (!DISABLED_LINE_RE.test(line)) {
        const m = line.match(/^(\s*)(.*)$/);
        rawLines[i] = `${m[1]}${DISABLED_MODEL_TAG}${m[2]}`;
      }
    } else {
      const stripped = stripDisabledMarker(line);
      if (stripped.tagged) {
        rawLines[i] = stripped.line;
      }
    }
  }

  const finalBody = `${rawLines.join('\n').replace(/\n+$/, '')}\n`;
  atomicWriteText(patchPath, finalBody);

  appendAuditEntry(dshHome, {
    action: 'routing.model-toggle',
    target,
    summary: `${disabled ? '停用' : '启用'}模型 ${providerId}/${modelId}`,
    snapshotId: preSnap.snapshot.id,
    ok: true,
  });

  return {
    ok: true,
    changed: true,
    dryRun: false,
    target,
    providerId,
    modelId,
    disabled,
    preSnapshotId: preSnap.snapshot.id,
    patchPath,
    restartHint: `已${disabled ? '停用' : '启用'}模型 ${providerId}/${modelId}（重启 DSH 生效）`,
  };
}

function normalizeOptionalTuningValue(raw, validList) {
  if (raw === undefined) return { provided: false, value: null, clear: false };
  if (raw === null) return { provided: true, value: null, clear: true };
  const s = String(raw).trim().toLowerCase();
  if (!s || s === 'default' || s === 'inherit' || s === 'unset') {
    return { provided: true, value: null, clear: true };
  }
  if (!validList.includes(s)) {
    return { provided: true, error: `非法取值 "${raw}"，允许值: ${validList.join(', ')} 或 default` };
  }
  return { provided: true, value: s, clear: false };
}

function applyScalarPropInRange(rawLines, startLine, endLine, propIndent, existingLineIdx, insertBeforeLineIdx, key, parsedSpec) {
  if (!parsedSpec.provided) return { changed: false, deltaLines: 0 };
  if (parsedSpec.clear) {
    if (existingLineIdx === -1) return { changed: false, deltaLines: 0 };
    rawLines.splice(existingLineIdx, 1);
    return { changed: true, deltaLines: -1 };
  }
  const nextLine = `${' '.repeat(propIndent)}${key}: ${parsedSpec.value}`;
  if (existingLineIdx !== -1) {
    const orig = rawLines[existingLineIdx];
    const clean = stripYamlComment(orig);
    const commentSuffix = orig.slice(clean.length);
    const existingVal = unquoteYamlScalar((splitKeyValue(clean.trimStart()) || {}).val || '');
    if (existingVal === parsedSpec.value) return { changed: false, deltaLines: 0 };
    rawLines[existingLineIdx] = `${nextLine}${commentSuffix}`;
    return { changed: true, deltaLines: 0 };
  }
  const insertAt = insertBeforeLineIdx !== -1 ? insertBeforeLineIdx : Math.min(endLine + 1, rawLines.length);
  rawLines.splice(insertAt, 0, nextLine);
  return { changed: true, deltaLines: 1 };
}

/**
 * L2 keyless tuning of `reasoning` and `cacheRetention` on a `llm-pi-ai` provider block.
 */
export function tuneProviderRouting(dshHome, options = {}) {
  const target = normalizeProfileTarget(options.target) || detectActiveProfile({ ctx: options.ctx, dshHome });
  const providerId = String(options.providerId || '').trim();
  const dryRun = options.dryRun === true;

  if (!providerId || !SAFE_KEY_ID_RE.test(providerId)) {
    return { ok: false, error: '无效的提供商 ID' };
  }

  const reasoningSpec = normalizeOptionalTuningValue(options.reasoning, THINKING_LEVELS);
  if (reasoningSpec.error) return { ok: false, error: `reasoning 参数错误: ${reasoningSpec.error}` };
  const cacheSpec = normalizeOptionalTuningValue(options.cacheRetention, CACHE_RETENTION_VALUES);
  if (cacheSpec.error) return { ok: false, error: `cacheRetention 参数错误: ${cacheSpec.error}` };
  if (!reasoningSpec.provided && !cacheSpec.provided) {
    return { ok: false, error: '请至少提供 reasoning 或 cacheRetention 之一' };
  }

  const patchPath = path.join(dshHome, 'profiles', target, 'cordis.patch.yml');
  const existingText = safeReadText(patchPath);
  if (existingText === null) {
    return { ok: false, error: `未找到 ${target} 档案的 cordis.patch.yml` };
  }

  const doc = parsePiAiRoutingDoc(existingText);
  const prov = doc.providers.find((p) => p.id === providerId);
  if (!prov) {
    return { ok: false, error: `在 ${target} 中未找到提供商 ${providerId}` };
  }

  const willChangeReasoning =
    reasoningSpec.provided &&
    (reasoningSpec.clear ? Boolean(prov.reasoning) : prov.reasoning !== reasoningSpec.value);
  const willChangeCache =
    cacheSpec.provided &&
    (cacheSpec.clear ? Boolean(prov.cacheRetention) : prov.cacheRetention !== cacheSpec.value);

  if (!willChangeReasoning && !willChangeCache) {
    return {
      ok: true,
      changed: false,
      dryRun,
      target,
      providerId,
      reasoning: prov.reasoning || '',
      cacheRetention: prov.cacheRetention || '',
      message: `提供商 ${providerId} 当前路由参数无需调整`,
    };
  }

  if (dryRun) {
    return {
      ok: true,
      changed: true,
      dryRun: true,
      target,
      providerId,
      reasoning: reasoningSpec.provided ? (reasoningSpec.clear ? '' : reasoningSpec.value) : prov.reasoning,
      cacheRetention: cacheSpec.provided ? (cacheSpec.clear ? '' : cacheSpec.value) : prov.cacheRetention,
      message: `Dry-Run: 预计更新 ${providerId} 路由参数`,
    };
  }

  const preSnap = createSnapshot(
    dshHome,
    target,
    'auto-routing',
    `微调 ${providerId} 路由参数前自动快照`,
  );

  const rawLines = existingText.replace(/\r\n/g, '\n').split('\n');
  let anchorIdx = prov.modelsLineIdx !== -1 ? prov.modelsLineIdx : prov.lastPropEndLine + 1;
  let endLine = prov.endLine;

  // Apply cacheRetention first if removing/inserting below, or adjust indices cleanly
  let rLine = prov.reasoningLineIdx;
  let cLine = prov.cacheRetentionLineIdx;

  const rRes = applyScalarPropInRange(rawLines, prov.startLine, endLine, prov.propIndent, rLine, anchorIdx, 'reasoning', reasoningSpec);
  if (rRes.deltaLines !== 0) {
    endLine += rRes.deltaLines;
    if (anchorIdx !== -1 && rLine === -1) anchorIdx += rRes.deltaLines;
    if (cLine !== -1 && ((rLine !== -1 && cLine > rLine) || (rLine === -1 && cLine >= anchorIdx - rRes.deltaLines))) {
      cLine += rRes.deltaLines;
    }
  }

  applyScalarPropInRange(rawLines, prov.startLine, endLine, prov.propIndent, cLine, anchorIdx, 'cacheRetention', cacheSpec);

  const finalBody = `${rawLines.join('\n').replace(/\n+$/, '')}\n`;
  atomicWriteText(patchPath, finalBody);

  const nextReasoning = reasoningSpec.provided ? (reasoningSpec.clear ? '' : reasoningSpec.value) : prov.reasoning;
  const nextCache = cacheSpec.provided ? (cacheSpec.clear ? '' : cacheSpec.value) : prov.cacheRetention;

  appendAuditEntry(dshHome, {
    action: 'routing.tune',
    target,
    summary: `微调 ${providerId} 参数 (reasoning=${nextReasoning || 'default'}, cache=${nextCache || 'default'})`,
    snapshotId: preSnap.snapshot.id,
    ok: true,
  });

  return {
    ok: true,
    changed: true,
    dryRun: false,
    target,
    providerId,
    reasoning: nextReasoning,
    cacheRetention: nextCache,
    preSnapshotId: preSnap.snapshot.id,
    patchPath,
    restartHint: `已更新 ${providerId} 路由参数（reasoning=${nextReasoning || '默认'}, cacheRetention=${nextCache || '默认'}）`,
  };
}

export function formatRoutingText(report) {
  if (!report || !report.ok) return report?.error || '模型路由读取失败';
  const s = report.summary || {};
  const lines = [
    `模型路由健康矩阵 (${report.target})：提供商 ${s.providerCount || 0}（健康 ${s.healthyProviders || 0} / 警告 ${s.warnProviders || 0} / 错误 ${s.errorProviders || 0}）· 模型 ${s.activeModels || 0}/${s.totalModels || 0} 启用 · 孤儿凭据 ${s.orphanCredentialCount || 0}`,
  ];
  for (const p of report.providers || []) {
    const tag = p.status === 'healthy' ? 'OK' : p.status.toUpperCase();
    const tuneParts = [];
    if (p.reasoning) tuneParts.push(`reasoning=${p.reasoning}`);
    if (p.cacheRetention) tuneParts.push(`cache=${p.cacheRetention}`);
    const tuneStr = tuneParts.length > 0 ? ` [${tuneParts.join(', ')}]` : '';
    lines.push(
      `- [${tag}] ${p.id} (${p.effectiveApi}) · 模型 ${p.activeModelCount}/${p.totalModels} · ${p.apiKeyEnv || '无 env 键'}:${p.keyConfigured ? '就绪' : '缺失'}${tuneStr}`,
    );
    for (const c of p.checks || []) {
      if (c.severity === 'error' || c.severity === 'warn') {
        lines.push(`    * (${c.severity}) ${c.message}`);
      }
    }
  }
  if (Array.isArray(report.orphanCredentialKeys) && report.orphanCredentialKeys.length > 0) {
    lines.push(`未引用孤儿凭据键: ${report.orphanCredentialKeys.map((k) => k.key).join(', ')}`);
  }
  return lines.join('\n');
}
