<div align="center">

<img src="Assets/whale-girl-transparent.png" width="124" alt="DSHGuard" />

# DSHGuard（DSH 守护壳）

**Out-of-Band Windows Supervisor, Web/Desktop Dual-Track Manager & Credential Vault for DeepSeek Harness (DSH)**

[简体中文](README.md) ｜ **English** ｜ [Companion Plugin `@gluztm/dsh-guard`](packages/dsh-guard/README.en.md) ｜ [Release Notes](RELEASE-NOTES.md)

[![Latest Release](https://img.shields.io/github/v/release/gluztm/DSHGuard?style=flat-square&color=2563EB&label=Release)](https://github.com/gluztm/DSHGuard/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4?style=flat-square&logo=windows&logoColor=white)](https://github.com/gluztm/DSHGuard/releases/latest)
[![Dual Track](https://img.shields.io/badge/DSH%20Targets-Web%20%2B%20Desktop%20Dual--Track-16A34A?style=flat-square)](#why-an-out-of-band-supervisor--companion-plugin)
[![SelfTest](https://img.shields.io/badge/SelfTest-1199%20Passed-22C55E?style=flat-square)](#contributing)
[![License](https://img.shields.io/github/license/gluztm/DSHGuard?style=flat-square&color=64748B)](LICENSE)

<br />

**[📥 Download Windows Installer (2.5.1 · Non-Admin · In-App Hot-Update)](https://github.com/gluztm/DSHGuard/releases/latest)**
&nbsp;&nbsp;·&nbsp;&nbsp;
**[🧩 Install Companion DSH Plugin `@gluztm/dsh-guard`](packages/dsh-guard/README.en.md)**
<br />
<sub><b>2.5.1 Release Ready</b>: Full DSH 0.3.x / 0.4.x compatibility (verified 0.4.0-rc.1 · <code>stable</code> desktop feed / Node &gt;=24.22.3 / 3-gen HTTP auth) · Seamless In-App Hot Update · 5-Node Smart GitHub Routing · Local DSH-Only Usage Hub · Companion <code>@gluztm/dsh-guard</code> v2.9.0 with <code>dsh-chief 4.0</code> bridge.</sub>

</div>

---

**DSHGuard** is a Windows desktop guard shell（守护壳）designed for both the **DeepSeek Harness (DSH) Web Engine** and the **Official Electron Desktop App**. It snapshots configurations and plugins before every change, recovers broken startups from outside the DSH process, browses and manages 10,700+ community plugins locally, and provides a 2.4.0 Zero-Cache Credential & Provider Vault (with URL+Key file drop & plaintext non-subscription Agent reader) — all through a zero-CLI graphical interface.

> [!NOTE]
> **Language Notice**: The desktop application's UI is **Chinese-only** (no localization layer exists today, and self-tests explicitly verify Chinese copy boundaries). This README maps every English concept directly to the Chinese labels you will see on screen.

---

## Why an Out-of-Band Supervisor + Companion Plugin?

Users occasionally ask why **DSHGuard** ships as a standalone Windows `.exe` instead of living solely inside DSH as a plugin. Being **out-of-band** is its superpower — and pairing it with the cross-platform companion plugin [`@gluztm/dsh-guard`](packages/dsh-guard/README.en.md) bridges both worlds:

| Scenario | Typical In-Process DSH Plugin | DSHGuard (`.exe`) + Companion [`@gluztm/dsh-guard`](packages/dsh-guard/README.en.md) |
| --- | --- | --- |
| **Broken `cordis.patch.yml` or bad plugin prevents DSH from booting** | Dies with the DSH host; no UI left to recover | **Lives outside the engine**: inspect startup failure tail logs, auto-repair broken links/YAML (after backup), roll back snapshots, or revert pinned DSH versions |
| **Managing both Web & Official Desktop tracks** | Official CLI refuses to manage `desktop` profile; plugins only see one track | **Click the top-left whale icon** (animated transition & crisp coin-flip SFX) to switch between Web (blue badge) and Desktop (green badge); independent manifests, pnpm execution, and snapshots |
| **API Keys, Providers & Zero-Cache Import** | Hand-editing `.credentials.yaml` and multi-layer `cordis.patch.yml` | **2.4.0 Zero-Cache Credential Hub**: click cards to expand inline settings, auto-append `/v1` or `/v1beta` across 4 protocols, pick probed models from a searchable dropdown, test individual model connectivity, drag-and-drop URL+Key files, or 1-click read non-subscription keys from local Agents |
| **Web sidebar & in-chat health audit** | Requires leaving chat or running manual shell checks | Install cross-platform companion plugin [`@gluztm/dsh-guard`](packages/dsh-guard/README.en.md) for a live **DSH Web right-sidebar health panel** + `/guard` & `dsh_guard_*` read-only tools, spawning DSHGuard on Windows when needed |
| **Unstable GitHub connectivity** | Silent timeouts during catalog fetch or git-based plugin installs | **Single centralized GitHub route table** (Auto / Mirror-first / Direct only) with per-command temporary git URL rewrite that never touches your global git config |

---

## What's Inside (9 Pages · `Ctrl+1` ~ `Ctrl+9`)

Built on the unified Oceanic Slate semantic design system (`Tokens.Dark/Light` + frosted Acrylic vs solid mode + 4-corner/edge drag resizing), **2.5.0** adds in-app hot updates (`DSHGuard-Portable-2.5.0.zip`), a dedicated **Usage（用量）** analytics hub (removing the low-traffic standalone Logs tab), and `Ctrl+1`–`Ctrl+9` (`Ctrl+0` also jumps to Usage) / `Ctrl+F` shortcuts:

| Shortcut | Page | What it covers |
| --- | --- | --- |
| `Ctrl+1` | **Status（状态）** | Running state, bound port, live output feed, Desktop home dashboard, right-hand service controls & DSH version card |
| `Ctrl+2` | **Snapshots（快照）** | Pre-change auto archives & manual checkpoints, per-item selective rollback, optional DSH version & plugin restore; never touches `.credentials.yaml` |
| `Ctrl+3` | **Trends（趋势）** | Four community leaderboards from `dsh.so`: Rising Stars, Weekly Downloads, Total Stars, and All-Time Downloads |
| `Ctrl+4` | **Usage（用量）** | **New in 2.5.0**: DSH-only local token & cost analytics with 4 interactive KPIs, clickable bar distribution chart (L0–L3 progressive disclosure), Request Logs / Provider / Model tables, and viewport-responsive sizing (`Ctrl+0` also opens) |
| `Ctrl+5` | **Plugins（插件）** | **Local Plugins（本地插件）**: search, sort (install/create/update/compatibility), per-plugin historical version picker, batch actions, **Update All（一键更新 N 个）**. **Find Plugins（寻找插件）**: 10,700+ community index with Ctrl+wheel cursor-anchored lightbox |
| `Ctrl+6` | **Unified（综合）** | **5-Tab Hub**: **Plugins（插件）**, **MCP**, **Skills**, **Prompts（提示词）**, and **Sessions（会话）** |
| `Ctrl+7` | **Credentials（凭据）** | **Zero-Cache Hub**: direct read of official `.credentials.yaml`, protected account blobs, per-track provider toggles, URL+Key file drop & plaintext non-subscription Agent reader |
| `Ctrl+8` | **Settings（设置）** | **General（常规）** + 5-node GitHub route mode; **Paths（路径）** + one-click **Auto-Configure（自动配置）** & log folder access; **Version（版本）** pinning & in-app hot update; **Advanced（高级）** mirrors & snapshot limits |
| `Ctrl+9` | **About（说明）** | Quick folder shortcuts (incl. Logs), FAQ, current version badge, and contributors (`@gluztm`, `@gemini-code-assist`, `@deepseek-ai`, Claude, ChatGPT, GLM) |

---

## Screenshots (2.4.0)

<p align="center">
  <img src="docs/screenshots/240-showcase.gif" alt="DSHGuard 2.4.0 Showcase" width="90%" /><br />
  <sub><b>2.4.0 Visual Walkthrough</b> · Dual-Track Supervisor · 4-Protocol Model Configurator · Frosted Glass · CC Switch Import · Gemini Aurora Egg</sub>
</p>

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/240-status-running-dark.png" alt="Status Page Running Dark (2.4.0)" /><br />
      <sub><b>Status（状态）</b> · Dual-track Web/Desktop control & 4-corner resizable frameless glass shell</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/2.1-状态页-桌面版.png" alt="Desktop Track Status Page" /><br />
      <sub><b>Desktop Track（桌面版）</b> · Independent overview, crisp coin-flip track toggle & launch controls</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/240-vault-dark.png" alt="Credential Vault Dark (2.4.0)" /><br />
      <sub><b>Credentials（凭据 · Dark Frosted Glass）</b> · 4-protocol suffix automation, thinking controls & per-model connectivity test</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/240-vault-light.png" alt="Credential Vault Light (2.4.0)" /><br />
      <sub><b>Credentials（凭据 · Light Frosted Glass）</b> · Symmetric dark/light semantic tokens with translucent frost</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/240-ccswitch-import-dark.png" alt="Zero-Cache Credential Importer" /><br />
      <sub><b>Credential Importer</b> · Drop any URL+Key file, read plaintext non-subscription Agents, write directly to DSH YAML</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/240-trends-dark.png" alt="Ecosystem Trends" /><br />
      <sub><b>Trends（生态趋势）</b> · Community leaderboards & built-in plugin marketplace</sub>
    </td>
  </tr>
</table>

---

## Requirements & Install

- **OS**: Windows 10 or 11 (64-bit)
- **Runtime**: Node.js LTS (the installer offers per-user non-admin setup automatically if missing)
- **Optional**: `pnpm` (required for Desktop track plugins or pnpm-based plugins), `Git` (required only for Git-hosted plugins)
- **Building from source**: requires **.NET 10 SDK**

### Option A: Windows Installer (Recommended)

1. Download `DSHGuard-Setup-2.5.0.exe` (or `DSHGuard-Portable-2.5.0.zip` for in-app hot updates) from **[GitHub Releases](https://github.com/gluztm/DSHGuard/releases/latest)** and verify its SHA256 checksum via `SHA256SUMS-2.5.0.txt` (see [SECURITY.md](SECURITY.md)).
   - **First-launch Windows SmartScreen note**: Since open-source releases do not include a commercial EV code-signing certificate, Windows SmartScreen may show a warning on first launch — click **"More info → Run anyway"** after verifying the SHA-256 hash.
2. Run the wizard — installs per-user under `%LOCALAPPDATA%\Programs\DSHGuard` with **zero administrator rights required**.
3. Launch DSHGuard and click **一键启动 Web 版** (Start Web) or **启动桌面版** (Start Desktop). Exiting the UI via **退出UI** or closing to the tray does **not** stop a running engine; use **终止 Web 版 / 结束桌面版** when you truly want to stop it.

### Option B: Companion DSH Plugin (`@gluztm/dsh-guard`)

```powershell
# Add directly to DSH Web profile (Sidebar UI + Usage + Plugin/MCP toggles + Blind-write creds + Config snapshots) or search @gluztm/dsh-guard in DSH plugin market:
dsh plugin --profile web add @gluztm/dsh-guard

# Optionally add to DSH Desktop profile:
dsh plugin --profile desktop add @gluztm/dsh-guard

# Or run the standalone CLI (Node.js >= 18):
node packages/dsh-guard/bin/dsh-guard.mjs status
```

---

## Design Decisions & Safety Boundaries

- **Supervise, don't take over**: DSHGuard respects an already-running external engine and checks port ownership before launching.
- **Minimal touch on `%USERPROFILE%\.dsh`**: treated as read-only by default. Automatic repair only triggers when backed-up startup blockers are found (`cordis.patch.yml` invalid syntax, malformed package entry, or stale links created by DSHGuard itself). Uninstalling DSHGuard (both data-preserving and full-cleanup modes) never touches `%USERPROFILE%\.dsh`.
- **Masked credentials & protected account blobs**: `.credentials.yaml` secret values stay masked in UI and logs, and non-API login state blocks are marked read-only so provider edits never corrupt existing DSH logins.
- **Per-track strict scoping**: snapshots remember whether they belong to `web` or `desktop`; rolling back a snapshot always restores to the snapshot's own target regardless of the current header toggle.

---

## Contributing

Bug reports (please attach logs from the **Logs** folder via **说明 → 日志目录** or **设置 → 路径** in our [Bug Issue Form](.github/ISSUE_TEMPLATE/bug_report.yml)), feature ideas, and pull requests are all welcome! See [CONTRIBUTING.md](CONTRIBUTING.md) for the full Chinese developer guide.

If **DSHGuard** saves you time, a **Star** ⭐ on GitHub helps others in the DSH ecosystem discover it!

```powershell
# Gates, single-file Release publish (0 warnings/errors gate), SelfTest & companion test:
powershell -NoProfile -ExecutionPolicy Bypass -File tools\check-target-hygiene.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\check-wiring-gate.ps1
dotnet publish DSHGuard.csproj -c Release -r win-x64
bin\Release\net10.0-windows\win-x64\publish\DSHGuard.exe --selftest
node packages/dsh-guard/test/smoke.mjs

# Build Inno Setup 6 installer (dist\):
powershell -NoProfile -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

---

## Contributors & License

Full attribution notes in [CONTRIBUTORS.md](CONTRIBUTORS.md): **[gluztm](https://github.com/gluztm)**, **[Gemini](https://github.com/gemini-code-assist)**, **[deepseek-ai](https://github.com/deepseek-ai)**, **Claude**, **ChatGPT**, **GLM**.

Released under the **GNU GPL v3** license — see [LICENSE](LICENSE).

```text
Copyright (c) 2026 DSHGuard contributors
```
