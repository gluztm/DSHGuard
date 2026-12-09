import fs from 'node:fs'
import path from 'node:path'
import crypto from 'node:crypto'
import { appendAuditEntry, atomicWriteText, detectActiveProfile, normalizeProfileTarget, resolveDshHome } from '../governance.mjs'
import { AUTO_SNAPSHOT_KEEP, CRED_SKIP_RE, RELEASE_URL, RESTORABLE_REL_RE, SNAPSHOT_SAFE_EXT_RE, locateGuardInstallation, resolveTargetProfile, safeReadJson, sha256File } from './common.mjs'

export function getSnapshotsRoot(dshHome) {
  return path.join(dshHome, 'guard-snapshots');
}

export function collectSnapshotCandidates(dshHome, target) {
  const p = normalizeProfileTarget(target) || detectActiveProfile();
  const dir = path.join(dshHome, 'profiles', p);
  const list = [
    { relPath: `profiles/${p}/cordis.patch.yml`, snapFile: 'profile-cordis.patch.yml', absPath: path.join(dir, 'cordis.patch.yml') },
    { relPath: `profiles/${p}/cordis.yml`, snapFile: 'profile-cordis.yml', absPath: path.join(dir, 'cordis.yml') },
    { relPath: `profiles/${p}/package.json`, snapFile: 'profile-package.json', absPath: path.join(dir, 'package.json') },
    { relPath: 'settings.yaml', snapFile: 'home-settings.yaml', absPath: path.join(dshHome, 'settings.yaml') },
  ];
  return list;
}

export function pruneOldAutoSnapshots(dshHome, keepCount = AUTO_SNAPSHOT_KEEP) {
  const root = getSnapshotsRoot(dshHome);
  if (!fs.existsSync(root)) return;
  let dirs = [];
  try {
    dirs = fs.readdirSync(root, { withFileTypes: true }).filter((d) => d.isDirectory());
  } catch {
    return;
  }

  const autoUnpinned = [];
  for (const d of dirs) {
    const full = path.join(root, d.name);
    const manifest = safeReadJson(path.join(full, 'manifest.json'));
    const kind = String(manifest?.kind || '');
    const pinned = Boolean(manifest?.pinned);
    if (!pinned && kind.startsWith('auto-')) {
      const ts = manifest?.createdAt ? Date.parse(manifest.createdAt) : 0;
      autoUnpinned.push({ full, ts, name: d.name });
    }
  }

  if (autoUnpinned.length <= keepCount) return;
  autoUnpinned.sort((a, b) => b.ts - a.ts || b.name.localeCompare(a.name));
  for (const old of autoUnpinned.slice(keepCount)) {
    try {
      fs.rmSync(old.full, { recursive: true, force: true });
    } catch {
      // Ignore cleanup errors for locked directories.
    }
  }
}

export function createSnapshot(dshHome, target = null, kind = 'manual', reason = '') {
  const normTarget = resolveTargetProfile(target) || detectActiveProfile();
  const now = new Date();
  const stamp = [
    now.getUTCFullYear(),
    String(now.getUTCMonth() + 1).padStart(2, '0'),
    String(now.getUTCDate()).padStart(2, '0'),
    '-',
    String(now.getUTCHours()).padStart(2, '0'),
    String(now.getUTCMinutes()).padStart(2, '0'),
    String(now.getUTCSeconds()).padStart(2, '0'),
    '-',
    String(now.getUTCMilliseconds()).padStart(3, '0'),
  ].join('');
  const safeKind = String(kind || 'manual').replace(/[^a-z0-9_-]/gi, '').slice(0, 24) || 'manual';
  const id = `${stamp}-${safeKind}-${normTarget}`;
  const snapDir = path.join(getSnapshotsRoot(dshHome), id);
  fs.mkdirSync(snapDir, { recursive: true });

  const candidates = collectSnapshotCandidates(dshHome, normTarget);
  const items = [];

  for (const cand of candidates) {
    if (CRED_SKIP_RE.test(cand.relPath) || !SNAPSHOT_SAFE_EXT_RE.test(cand.relPath)) continue;
    if (!fs.existsSync(cand.absPath)) continue;
    const raw = fs.readFileSync(cand.absPath);
    const dest = path.join(snapDir, cand.snapFile);
    fs.writeFileSync(dest, raw);
    items.push({
      relPath: cand.relPath,
      snapFile: cand.snapFile,
      sha256: crypto.createHash('sha256').update(raw).digest('hex'),
      size: raw.length,
    });
  }

  const manifest = {
    id,
    source: 'plugin',
    target: normTarget,
    kind: safeKind,
    reason: String(reason || (safeKind === 'manual' ? '手动配置快照' : safeKind)),
    createdAt: now.toISOString(),
    pinned: false,
    pinLabel: '',
    itemCount: items.length,
    items,
  };
  atomicWriteText(path.join(snapDir, 'manifest.json'), JSON.stringify(manifest, null, 2));
  if (safeKind.startsWith('auto-')) {
    pruneOldAutoSnapshots(dshHome, AUTO_SNAPSHOT_KEEP);
  } else {
    appendAuditEntry(dshHome, {
      action: 'snapshot.create',
      target: normTarget,
      summary: `${manifest.reason}（${items.length} 个文件）`,
      snapshotId: id,
      ok: true,
    });
  }
  return { ok: true, snapshot: manifest, dir: snapDir };
}

export function pinSnapshot(dshHome, snapshotId, pinned, pinLabel = '') {
  const id = String(snapshotId || '').trim();
  if (!id || /[\\/]|\.\./.test(id)) {
    return { ok: false, error: '无效的快照 ID' };
  }

  const snapDir = path.join(getSnapshotsRoot(dshHome), id);
  const manifestPath = path.join(snapDir, 'manifest.json');
  if (!fs.existsSync(manifestPath)) {
    return { ok: false, error: '仅支持置顶插件原生配置快照（~/.dsh/guard-snapshots）' };
  }

  const manifest = safeReadJson(manifestPath);
  if (!manifest || typeof manifest !== 'object') {
    return { ok: false, error: '快照清单已损坏或无法解析' };
  }

  const nextPinned = Boolean(pinned);
  const nextLabel = nextPinned ? String(pinLabel || '').trim().slice(0, 60) : '';
  manifest.pinned = nextPinned;
  manifest.pinLabel = nextLabel;
  atomicWriteText(manifestPath, JSON.stringify(manifest, null, 2));

  appendAuditEntry(dshHome, {
    action: nextPinned ? 'snapshot.pin' : 'snapshot.unpin',
    target: String(manifest.target || 'web'),
    summary: nextPinned ? `置顶保护快照${nextLabel ? ` (${nextLabel})` : ''}` : '取消快照置顶',
    snapshotId: id,
    ok: true,
  });

  return {
    ok: true,
    snapshotId: id,
    pinned: nextPinned,
    pinLabel: nextLabel,
  };
}


export function readSnapshotRecordsFromDir(rootDir, sourceKind, dshHome) {
  if (!rootDir || !fs.existsSync(rootDir)) return [];
  let dirs = [];
  try {
    dirs = fs.readdirSync(rootDir, { withFileTypes: true }).filter((d) => d.isDirectory());
  } catch {
    return [];
  }

  const records = [];
  for (const d of dirs) {
    const full = path.join(rootDir, d.name);
    const manifest = safeReadJson(path.join(full, 'manifest.json'));
    let createdAt = manifest?.createdAt || manifest?.CreatedAt || null;
    if (!createdAt) {
      try {
        createdAt = fs.statSync(full).mtime.toISOString();
      } catch {
        createdAt = null;
      }
    }

    const rawItems = Array.isArray(manifest?.items)
      ? manifest.items
      : Array.isArray(manifest?.Items)
        ? manifest.Items
        : null;

    let files = [];
    if (rawItems) {
      files = rawItems
        .map((it) => {
          const relPath = String(it.relPath || it.RelPath || '').replace(/\\/g, '/');
          const snapFile = String(it.snapFile || it.SnapFile || path.basename(relPath));
          if (!snapFile || CRED_SKIP_RE.test(snapFile) || CRED_SKIP_RE.test(relPath)) return null;
          const snapSha = it.sha256 || it.Sha256 || sha256File(path.join(full, snapFile));
          let status = 'unknown';
          if (relPath) {
            const livePath = path.join(dshHome, ...relPath.split('/'));
            if (!fs.existsSync(livePath)) {
              status = 'missing_now';
            } else {
              const liveSha = sha256File(livePath);
              status = liveSha && snapSha ? (liveSha === snapSha ? 'same' : 'modified') : 'unknown';
            }
          }
          return {
            name: snapFile,
            relPath: relPath || snapFile,
            size: Number(it.size || it.Size || 0),
            sha256: snapSha,
            status,
            restorableInPlugin: RESTORABLE_REL_RE.test(relPath) && SNAPSHOT_SAFE_EXT_RE.test(snapFile),
          };
        })
        .filter(Boolean);
    } else if (Array.isArray(manifest?.files)) {
      files = manifest.files
        .filter((f) => typeof f === 'string' && !CRED_SKIP_RE.test(f))
        .map((f) => ({
          name: f,
          relPath: f,
          size: 0,
          sha256: null,
          status: 'unknown',
          restorableInPlugin: false,
        }));
    } else {
      try {
        const listed = fs.readdirSync(full, { withFileTypes: true }).filter((f) => f.isFile() && f.name !== 'manifest.json');
        files = listed
          .filter((f) => !CRED_SKIP_RE.test(f.name))
          .map((f) => {
            const p = path.join(full, f.name);
            let size = 0;
            try {
              size = fs.statSync(p).size;
            } catch {
              size = 0;
            }
            return {
              name: f.name,
              relPath: f.name,
              size,
              sha256: sha256File(p),
              status: 'unknown',
              restorableInPlugin: false,
            };
          });
      } catch {
        files = [];
      }
    }

    const changedCount = files.filter((f) => f.status === 'modified' || f.status === 'missing_now').length;
    records.push({
      id: String(manifest?.id || manifest?.Id || d.name),
      source: manifest?.source || sourceKind,
      dir: full,
      target: manifest?.target || manifest?.Target || (d.name.includes('desktop') ? 'desktop' : 'web'),
      kind: manifest?.kind || manifest?.Kind || 'snapshot',
      reason: manifest?.reason || manifest?.Reason || '',
      createdAt,
      pinned: Boolean(manifest?.pinned ?? manifest?.Pinned),
      pinLabel: String(manifest?.pinLabel ?? manifest?.PinLabel ?? ''),
      itemCount: Number(manifest?.itemCount || manifest?.ItemCount || files.length),
      changedCount,
      restorableCount: files.filter((f) => f.restorableInPlugin).length,
      files,
    });
  }
  return records;
}

export function inspectSnapshots(options = {}) {
  const dshHome = resolveDshHome(options.dshHome);
  const guard = options.guard || locateGuardInstallation(options);
  const limit = Number.isFinite(options.limit) ? Math.max(1, Math.min(50, options.limit)) : 10;
  const targetFilter = options.target && options.target !== 'all'
    ? (normalizeProfileTarget(String(options.target)) || 'all')
    : 'all';

  const isolateGuardOnly = Boolean(options.guardHome && !options.dshHome && !process.env.DSH_HOME);
  const pluginRoot = getSnapshotsRoot(dshHome);
  const pluginRecs = isolateGuardOnly ? [] : readSnapshotRecordsFromDir(pluginRoot, 'plugin', dshHome);
  const desktopRecs = guard.snapshotsDir && path.resolve(guard.snapshotsDir) !== path.resolve(pluginRoot)
    ? readSnapshotRecordsFromDir(guard.snapshotsDir, 'desktop', dshHome)
    : [];

  const merged = new Map();
  for (const r of [...pluginRecs, ...desktopRecs]) {
    if (!merged.has(r.id)) merged.set(r.id, r);
  }

  let snapshots = Array.from(merged.values()).sort((a, b) => {
    const ta = a.createdAt ? Date.parse(a.createdAt) : 0;
    const tb = b.createdAt ? Date.parse(b.createdAt) : 0;
    return tb - ta || b.id.localeCompare(a.id);
  });

  if (targetFilter !== 'all') {
    snapshots = snapshots.filter((s) => s.target === targetFilter || s.target === 'all');
  }

  return {
    available: snapshots.length > 0 || fs.existsSync(pluginRoot) || Boolean(guard.snapshotsDir && fs.existsSync(guard.snapshotsDir)),
    guardInstalled: Boolean(guard.installed),
    releaseUrl: RELEASE_URL,
    pluginSnapshotsDir: pluginRoot,
    snapshotsDir: guard.snapshotsDir || pluginRoot,
    total: snapshots.length,
    snapshots: snapshots.slice(0, limit),
  };
}

export function restoreSnapshotConfig(dshHome, guard, snapshotId) {
  const id = String(snapshotId || '').trim();
  if (!id || /[\\/]|\.\./.test(id)) {
    return { ok: false, error: '无效的快照 ID' };
  }

  const listed = inspectSnapshots({ dshHome, guard, limit: 50 });
  const snap = listed.snapshots.find((s) => s.id === id);
  if (!snap) {
    return { ok: false, error: `未找到快照 ${id}` };
  }

  const restorable = snap.files.filter((f) => f.restorableInPlugin);
  if (restorable.length === 0) {
    return {
      ok: false,
      error: '该快照仅包含桌面端级产物（如二进制包、注册表或非 YAML 档案），请在插件边界说明中使用原生桌面端还原',
    };
  }

  const preSnapTarget = snap.target === 'all' ? 'all' : (resolveTargetProfile(snap.target) || 'web');
  const preSnap = createSnapshot(
    dshHome,
    preSnapTarget,
    'pre-restore',
    `恢复快照 ${id} 前自动备份`,
  );

  const restoredFiles = [];
  const skippedFiles = [];
  const resolvedHome = path.resolve(dshHome);

  for (const f of snap.files) {
    if (!f.restorableInPlugin) {
      skippedFiles.push({ relPath: f.relPath, reason: '超出伴生插件白名单范围' });
      continue;
    }
    const snapFile = String(f.snapFile || f.name || '').trim();
    if (!snapFile || CRED_SKIP_RE.test(snapFile) || CRED_SKIP_RE.test(f.relPath) || /[\\/]|\.\./.test(snapFile)) {
      skippedFiles.push({ relPath: f.relPath, reason: '安全跳过' });
      continue;
    }

    const srcFile = path.join(snap.dir, snapFile);
    const destFile = path.resolve(resolvedHome, ...f.relPath.split('/'));
    if (!destFile.startsWith(`${resolvedHome}${path.sep}`)) {
      skippedFiles.push({ relPath: f.relPath, reason: '路径越界保护' });
      continue;
    }
    if (!fs.existsSync(srcFile)) {
      skippedFiles.push({ relPath: f.relPath, reason: '快照文件缺失' });
      continue;
    }

    const content = fs.readFileSync(srcFile, 'utf8');
    atomicWriteText(destFile, content);
    restoredFiles.push(f.relPath);
  }

  appendAuditEntry(dshHome, {
    action: 'snapshot.restore',
    target: preSnapTarget,
    summary: `从快照 ${id} 恢复 ${restoredFiles.length} 个配置文件`,
    snapshotId: preSnap.snapshot.id,
    ok: restoredFiles.length > 0,
  });

  return {
    ok: restoredFiles.length > 0,
    snapshotId: id,
    preRestoreId: preSnap.snapshot.id,
    restoredFiles,
    skippedFiles,
  };
}


export function formatSnapshotsText(snapReport) {
  const lines = [
    `[dsh-guard] 快照目录: ${snapReport.pluginSnapshotsDir}`,
    `累计快照: ${snapReport.total} 份（展示最近 ${snapReport.snapshots.length} 份）`,
  ];
  if (snapReport.snapshots.length === 0) {
    lines.push('暂无快照。在插件 UI 快照页签或运行 /guard backup 即可生成本地配置快照。');
    return lines.join('\n');
  }
  for (const s of snapReport.snapshots) {
    const srcTag = s.source === 'desktop' ? '桌面端' : '插件';
    const pinTag = s.pinned ? '📌 ' : '';
    const diffTag = s.changedCount > 0 ? ` · 与磁盘有 ${s.changedCount} 处差异` : '';
    lines.push(`- ${pinTag}${s.id} [${srcTag}/${s.target}/${s.kind}]${s.reason ? ` (${s.reason})` : ''} · ${s.itemCount} 文件${diffTag}`);
  }
  return lines.join('\n');
}
