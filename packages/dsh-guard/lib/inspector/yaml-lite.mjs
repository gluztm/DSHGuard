import fs from 'node:fs'
import path from 'node:path'

export function unquoteYamlScalar(raw) {
  const s = String(raw || '').trim();
  if (!s) return '';
  if ((s.startsWith('"') && s.endsWith('"')) || (s.startsWith("'") && s.endsWith("'"))) {
    const inner = s.slice(1, -1);
    if (s.startsWith('"')) {
      return inner.replace(/\\"/g, '"').replace(/\\\\/g, '\\').replace(/\\n/g, '\n');
    }
    return inner.replace(/''/g, "'");
  }
  return s;
}

export function stripYamlComment(line) {
  let inSingle = false;
  let inDouble = false;
  let escaped = false;
  for (let i = 0; i < line.length; i += 1) {
    const ch = line[i];
    if (escaped) {
      escaped = false;
      continue;
    }
    if (inDouble && ch === '\\') {
      escaped = true;
      continue;
    }
    if (ch === "'" && !inDouble) {
      inSingle = !inSingle;
      continue;
    }
    if (ch === '"' && !inSingle) {
      inDouble = !inDouble;
      continue;
    }
    if (ch === '#' && !inSingle && !inDouble) {
      if (i === 0 || /\s/.test(line[i - 1])) {
        return line.slice(0, i).replace(/\s+$/, '');
      }
    }
  }
  return line.replace(/\s+$/, '');
}

export function splitKeyValue(trimmed) {
  let inSingle = false;
  let inDouble = false;
  let escaped = false;
  for (let i = 0; i < trimmed.length; i += 1) {
    const ch = trimmed[i];
    if (escaped) {
      escaped = false;
      continue;
    }
    if (inDouble && ch === '\\') {
      escaped = true;
      continue;
    }
    if (ch === "'" && !inDouble) {
      inSingle = !inSingle;
      continue;
    }
    if (ch === '"' && !inSingle) {
      inDouble = !inDouble;
      continue;
    }
    if (ch === ':' && !inSingle && !inDouble) {
      const next = trimmed[i + 1];
      if (next === undefined || /\s/.test(next)) {
        const key = unquoteYamlScalar(trimmed.slice(0, i).trim());
        const val = trimmed.slice(i + 1).trim();
        return { key, val };
      }
    }
  }
  return null;
}

export function parseSimpleScalar(rawVal) {
  const s = String(rawVal || '').trim();
  if (!s) return undefined;
  if (s === 'true') return true;
  if (s === 'false') return false;
  if (s === 'null' || s === '~') return null;
  if (/^!!js\b/.test(s)) return { __jsTag: s };
  if (/^-?\d+(?:\.\d+)?$/.test(s)) return Number(s);
  if ((s.startsWith('[') && s.endsWith(']')) || (s.startsWith('{') && s.endsWith('}'))) {
    try {
      return JSON.parse(s.replace(/'([^'\\]*(?:\\.[^'\\]*)*)'/g, '"$1"'));
    } catch {
      return s;
    }
  }
  return unquoteYamlScalar(s);
}

/**
 * Indentation-driven lightweight YAML parser tailored for Cordis cordis.patch.yml / cordis.yml.
 * Preserves top-level patch structure (`- insert:` and `- id:`) without executing YAML tags.
 */
export function parseYamlStructure(text) {
  if (!text) return [];
  const rawLines = text.replace(/\r\n/g, '\n').split('\n');
  const tokens = [];
  for (let idx = 0; idx < rawLines.length; idx += 1) {
    const clean = stripYamlComment(rawLines[idx]);
    if (!clean.trim()) continue;
    const indent = clean.length - clean.trimStart().length;
    tokens.push({ lineIdx: idx, indent, text: clean.trimStart(), raw: rawLines[idx] });
  }

  let cursor = 0;

  function parseBlock(minIndent) {
    if (cursor >= tokens.length) return null;
    const first = tokens[cursor];
    if (first.indent < minIndent) return null;
    if (first.text === '-' || first.text.startsWith('- ')) {
      return parseSequence(first.indent);
    }
    return parseMapping(first.indent);
  }

  function parseSequence(seqIndent) {
    const arr = [];
    while (cursor < tokens.length) {
      const tok = tokens[cursor];
      if (tok.indent < seqIndent) break;
      if (tok.indent !== seqIndent || !(tok.text === '-' || tok.text.startsWith('- '))) break;
      const startLine = tok.lineIdx;
      const afterDash = tok.text === '-' ? '' : tok.text.slice(2).trimStart();
      cursor += 1;

      if (!afterDash) {
        const val = cursor < tokens.length && tokens[cursor].indent > seqIndent
          ? parseBlock(seqIndent + 1)
          : null;
        if (val && typeof val === 'object' && !Array.isArray(val)) {
          val.__lineRange = [startLine, cursor > 0 ? tokens[cursor - 1].lineIdx : startLine];
        }
        arr.push(val);
        continue;
      }

      const kv = splitKeyValue(afterDash);
      if (kv) {
        const obj = {};
        const itemIndent = seqIndent + 2;
        if (kv.val === '|' || kv.val === '>') {
          const lines = [];
          while (cursor < tokens.length && tokens[cursor].indent >= itemIndent + 1) {
            lines.push(tokens[cursor].text);
            cursor += 1;
          }
          obj[kv.key] = lines.join('\n');
        } else if (!kv.val) {
          if (cursor < tokens.length && tokens[cursor].indent > seqIndent) {
            // Handle `- insert:` followed by same-indent `- ...` or deeper indent mapping/list
            obj[kv.key] = parseBlock(seqIndent + 1);
          } else {
            obj[kv.key] = null;
          }
        } else {
          obj[kv.key] = parseSimpleScalar(kv.val);
        }

        while (cursor < tokens.length) {
          const next = tokens[cursor];
          if (next.indent < itemIndent) break;
          if (next.indent === seqIndent && (next.text === '-' || next.text.startsWith('- '))) break;
          if (next.indent > itemIndent && !splitKeyValue(next.text)) {
            cursor += 1;
            continue;
          }
          if (next.indent === itemIndent) {
            const subKv = splitKeyValue(next.text);
            if (!subKv) {
              cursor += 1;
              continue;
            }
            cursor += 1;
            if (subKv.val === '|' || subKv.val === '>') {
              const lines = [];
              while (cursor < tokens.length && tokens[cursor].indent > itemIndent) {
                lines.push(tokens[cursor].text);
                cursor += 1;
              }
              obj[subKv.key] = lines.join('\n');
            } else if (!subKv.val) {
              obj[subKv.key] = cursor < tokens.length && tokens[cursor].indent > itemIndent
                ? parseBlock(itemIndent + 1)
                : null;
            } else {
              obj[subKv.key] = parseSimpleScalar(subKv.val);
            }
          } else {
            break;
          }
        }
        obj.__lineRange = [startLine, cursor > 0 ? tokens[cursor - 1].lineIdx : startLine];
        arr.push(obj);
      } else {
        arr.push(parseSimpleScalar(afterDash));
      }
    }
    return arr;
  }

  function parseMapping(mapIndent) {
    const obj = {};
    while (cursor < tokens.length) {
      const tok = tokens[cursor];
      if (tok.indent < mapIndent) break;
      if (tok.indent !== mapIndent) break;
      if (tok.text === '-' || tok.text.startsWith('- ')) break;
      const kv = splitKeyValue(tok.text);
      if (!kv) {
        cursor += 1;
        continue;
      }
      cursor += 1;
      if (kv.val === '|' || kv.val === '>') {
        const lines = [];
        while (cursor < tokens.length && tokens[cursor].indent > mapIndent) {
          lines.push(tokens[cursor].text);
          cursor += 1;
        }
        obj[kv.key] = lines.join('\n');
      } else if (!kv.val) {
        if (cursor < tokens.length) {
          const nxt = tokens[cursor];
          if (nxt.indent > mapIndent || (nxt.indent === mapIndent && (nxt.text === '-' || nxt.text.startsWith('- ')))) {
            obj[kv.key] = parseBlock(nxt.indent);
          } else {
            obj[kv.key] = null;
          }
        } else {
          obj[kv.key] = null;
        }
      } else {
        obj[kv.key] = parseSimpleScalar(kv.val);
      }
    }
    return obj;
  }

  const parsed = parseBlock(0);
  return parsed ?? [];
}

export function collectPatchNodes(parsed) {
  const list = Array.isArray(parsed)
    ? parsed
    : Array.isArray(parsed?.plugins)
      ? parsed.plugins
      : [];
  const entries = [];
  for (const item of list) {
    if (!item || typeof item !== 'object') continue;
    if (item.insert !== undefined && item.insert !== null) {
      const inserts = Array.isArray(item.insert) ? item.insert : [item.insert];
      for (const ins of inserts) {
        if (ins && typeof ins === 'object') {
          entries.push({
            kind: 'insert',
            id: typeof ins.id === 'string' ? ins.id : null,
            name: typeof ins.name === 'string' ? ins.name : null,
            disabled: ins.disabled === true,
            disabledRaw: ins.disabled,
            config: ins.config && typeof ins.config === 'object' ? ins.config : {},
            lineRange: ins.__lineRange || item.__lineRange || null,
          });
        }
      }
      continue;
    }
    entries.push({
      kind: 'override',
      id: typeof item.id === 'string' ? item.id : null,
      name: typeof item.name === 'string' ? item.name : null,
      disabled: item.disabled === true,
      disabledRaw: item.disabled,
      hasConfig: item.config !== undefined,
      config: item.config && typeof item.config === 'object' ? item.config : {},
      keys: Object.keys(item).filter((k) => k !== '__lineRange'),
      lineRange: item.__lineRange || null,
    });
  }
  return entries;
}

export function quoteYamlId(id) {
  const s = String(id || '');
  if (!s) return '""';
  const needsQuote =
    /^(?:@|!|&|\*|\?|:|-|\[|\{|#|%|\||>|'|"|`)/.test(s) ||
    /^(?:true|false|null|yes|no|on|off|~)$/i.test(s) ||
    /^-?\d+(?:\.\d+)?$/.test(s) ||
    /[:#\s]/.test(s) ||
    /: /.test(s);
  if (!needsQuote) return s;
  return `"${s.replace(/\\/g, '\\\\').replace(/"/g, '\\"')}"`;
}

export function findBrokenModuleLinks(profileDir) {
  const nodeModulesDir = path.join(profileDir, 'node_modules');
  const broken = [];
  if (!fs.existsSync(nodeModulesDir)) return broken;

  const inspectEntry = (pkgName, fullPath) => {
    try {
      const st = fs.lstatSync(fullPath);
      if (!st.isSymbolicLink()) return;
      let brokenTarget = null;
      try {
        brokenTarget = fs.readlinkSync(fullPath);
      } catch {
        brokenTarget = null;
      }
      if (!fs.existsSync(fullPath)) {
        broken.push({ name: pkgName, linkPath: fullPath, brokenTarget });
      }
    } catch {
      // Ignore unreadable entries.
    }
  };

  let entries = [];
  try {
    entries = fs.readdirSync(nodeModulesDir, { withFileTypes: true });
  } catch {
    return broken;
  }

  for (const dirent of entries) {
    const fullPath = path.join(nodeModulesDir, dirent.name);
    if (dirent.name.startsWith('@') && !dirent.isSymbolicLink() && dirent.isDirectory()) {
      try {
        const scoped = fs.readdirSync(fullPath, { withFileTypes: true });
        for (const sub of scoped) {
          inspectEntry(`${dirent.name}/${sub.name}`, path.join(fullPath, sub.name));
        }
      } catch {
        // Ignore unreadable scoped folder.
      }
    } else if (!dirent.name.startsWith('.')) {
      inspectEntry(dirent.name, fullPath);
    }
  }
  return broken;
}

export function collectApiKeyEnvs(node, outSet, depth = 0) {
  if (!node || typeof node !== 'object' || depth > 10) return;
  if (Array.isArray(node)) {
    for (const item of node) collectApiKeyEnvs(item, outSet, depth + 1);
    return;
  }
  for (const [k, v] of Object.entries(node)) {
    if (k === 'apiKeyEnv' && typeof v === 'string' && v.trim()) {
      outSet.add(v.trim());
    } else if (v && typeof v === 'object') {
      collectApiKeyEnvs(v, outSet, depth + 1);
    }
  }
}
