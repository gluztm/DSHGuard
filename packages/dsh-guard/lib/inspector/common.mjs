import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import crypto from 'node:crypto'
import { execFileSync } from 'node:child_process'
import { detectActiveProfile, normalizeProfileTarget } from '../governance.mjs'

export const PACKAGE_VERSION = '2.8.0';
export const DESKTOP_RELEASE_VERSION = '2.5.0';
export const REPO_URL = 'https://github.com/gluztm/DSHGuard';
export const RELEASE_URL = `https://github.com/gluztm/DSHGuard/releases/tag/${DESKTOP_RELEASE_VERSION}`;
export const INSTALLER_URL = `https://github.com/gluztm/DSHGuard/releases/download/${DESKTOP_RELEASE_VERSION}/DSHGuard-Setup-${DESKTOP_RELEASE_VERSION}.exe`;

export const SELF_PLUGIN_NAME = '@gluztm/dsh-guard';
export const SELF_LOADER_IDS = new Set(['dsh-guard', SELF_PLUGIN_NAME]);
export const MCP_CLIENT_PKG = '@deepseek-ai/dsh-mcp-client';
export const LLM_PLUGIN_IDS = new Set(['llm-pi-ai', '@deepseek-ai/dsh-llm-pi-ai']);
export const SYSTEM_PROMPT_IDS = new Set(['system-prompt', '@deepseek-ai/dsh-system-prompt']);
export const RESTORABLE_REL_RE = /^(?:profiles\/(?:web|desktop)\/(?:cordis\.patch\.yml|cordis\.yml|package\.json)|settings\.yaml)$/;
export const SNAPSHOT_SAFE_EXT_RE = /\.(?:ya?ml|json)$/i;
export const CRED_SKIP_RE = /(?:cred|secret|token|auth|\.pem$|\.key$)/i;
export const AUTO_SNAPSHOT_KEEP = 40;

export function resolveTargetProfile(target, fallback = detectActiveProfile()) {
  if (target === undefined || target === null || target === '' || target === 'all') return fallback;
  return normalizeProfileTarget(String(target), null);
}

export function safeReadText(filePath) {
  try {
    return fs.readFileSync(filePath, 'utf8');
  } catch {
    return null;
  }
}

export function safeReadJson(filePath) {
  const raw = safeReadText(filePath);
  if (!raw) return null;
  try {
    return JSON.parse(raw);
  } catch {
    return null;
  }
}

export function sha256Text(text) {
  return crypto.createHash('sha256').update(text, 'utf8').digest('hex');
}

export function sha256File(filePath) {
  try {
    const buf = fs.readFileSync(filePath);
    return crypto.createHash('sha256').update(buf).digest('hex');
  } catch {
    return null;
  }
}

export function readRegistryInstallLocation() {
  if (process.platform !== 'win32') return null;
  const regQueries = [
    { key: 'HKCU\\Software\\DSHGuard', valueName: 'InstallDir' },
    { key: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{9E1F7C34-5B2A-4D18-9C77-6A0E5D3B21F4}_is1', valueName: 'InstallLocation' },
    { key: 'HKLM\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{9E1F7C34-5B2A-4D18-9C77-6A0E5D3B21F4}_is1', valueName: 'InstallLocation' },
    { key: 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\DSHGuard', valueName: 'InstallLocation' },
    { key: 'HKLM\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\DSHGuard', valueName: 'InstallLocation' },
  ];
  for (const { key, valueName } of regQueries) {
    try {
      const out = execFileSync('reg.exe', ['query', key, '/v', valueName], {
        encoding: 'utf8',
        stdio: ['ignore', 'pipe', 'ignore'],
        timeout: 1500,
      });
      const match = new RegExp(`${valueName}\\s+REG_\\w+\\s+(.+)`, 'i').exec(out);
      if (match && match[1]) {
        const dir = match[1].trim().replace(/[\\/]+$/, '');
        if (dir) return dir;
      }
    } catch {
      // Registry key absent on this machine.
    }
  }
  return null;
}

export function locateGuardInstallation(options = {}) {
  if (options.disableLookup) {
    return {
      installed: false,
      platform: process.platform,
      exePath: null,
      guardHome: null,
      configDir: null,
      snapshotsDir: null,
      dataDir: null,
      via: null,
      releaseUrl: RELEASE_URL,
      installerUrl: INSTALLER_URL,
    };
  }

  const candidates = [];
  const pushCandidate = (dir, via) => {
    if (!dir) return;
    const resolved = path.resolve(dir);
    candidates.push({ exe: path.join(resolved, 'DSHGuard.exe'), home: resolved, via });
  };

  if (options.guardHome) {
    pushCandidate(options.guardHome, 'option');
  }
  if (process.env.DSHGUARD_HOME) {
    pushCandidate(process.env.DSHGUARD_HOME, 'env:DSHGUARD_HOME');
  }

  if (process.platform === 'win32' && !options.guardHome) {
    const regDir = readRegistryInstallLocation();
    if (regDir) pushCandidate(regDir, 'registry');
    if (process.env.LOCALAPPDATA) {
      pushCandidate(path.join(process.env.LOCALAPPDATA, 'Programs', 'DSHGuard'), 'localappdata');
      pushCandidate(path.join(process.env.LOCALAPPDATA, 'DSHGuard'), 'localappdata-root');
    }
    pushCandidate('D:\\Applications\\DSHGuard', 'default-d-apps');
    pushCandidate('C:\\Program Files\\DSHGuard', 'program-files');
  }

  for (const item of candidates) {
    if (fs.existsSync(item.exe)) {
      const guardHome = path.dirname(item.exe);
      const localAppData = process.env.LOCALAPPDATA || path.join(os.homedir(), 'AppData', 'Local');
      const dataCandidates = [
        path.join(guardHome, 'Snapshots'),
        path.join(localAppData, 'DSHGuard', 'Snapshots'),
      ];
      const snapshotsDir = dataCandidates.find((d) => fs.existsSync(d)) || dataCandidates[0];
      const configDir = path.join(guardHome, 'Config');
      return {
        installed: true,
        platform: process.platform,
        exePath: item.exe,
        guardHome,
        configDir: fs.existsSync(configDir) ? configDir : null,
        snapshotsDir,
        dataDir: path.dirname(snapshotsDir),
        via: item.via,
        releaseUrl: RELEASE_URL,
        installerUrl: INSTALLER_URL,
      };
    }
  }

  return {
    installed: false,
    platform: process.platform,
    exePath: null,
    guardHome: null,
    configDir: null,
    snapshotsDir: null,
    dataDir: null,
    via: null,
    releaseUrl: RELEASE_URL,
    installerUrl: INSTALLER_URL,
  };
}
