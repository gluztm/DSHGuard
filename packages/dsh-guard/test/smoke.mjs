import assert from 'node:assert/strict'
import { EventEmitter } from 'node:events'
import { execFileSync } from 'node:child_process'
import { existsSync, mkdtempSync, mkdirSync, readFileSync, rmSync, symlinkSync, writeFileSync } from 'node:fs'
import net from 'node:net'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import {
  apply,
  applyBlueprintImport,
  applyScene,
  approveAndExecuteChangePlan,
  buildHealthSummaryProjection,
  cancelChangePlan,
  createChangePlan,
  createEscalationTicket,
  createSnapshot,
  deleteCustomScene,
  detectActiveProfile,
  discoverProfiles,
  executeStorageCleanup,
  exportSanitizedBlueprint,
  formatBaselineText,
  formatBlueprintPlanText,
  formatChangePlansText,
  formatContextAuditText,
  formatHealthSummaryText,
  formatHealthText,
  formatLogRadarText,
  formatMcpProbeText,
  formatProfileDiffText,
  formatRoutingText,
  formatScenesText,
  formatSnapshotsText,
  formatStorageHygieneText,
  formatTicketsText,
  inspectContextAudit,
  inspectHealth,
  inspectLogRadar,
  inspectModelRouting,
  inspectProfileDiff,
  inspectSecurityBaseline,
  inspectSkills,
  inspectSnapshots,
  inspectStorageHygiene,
  listChangePlans,
  listEscalationTickets,
  listRecycleBatches,
  listScenes,
  openGuard,
  pinSnapshot,
  planBlueprintImport,
  planStorageCleanup,
  previewSceneApply,
  probeMcpServers,
  readAuditLog,
  readHealthSummaryProjection,
  redactLogLine,
  repairBrokenModuleLinks,
  restoreRecycleBatch,
  saveCustomScene,
  suggestEscalationTickets,
  syncProfileSections,
  toggleModelEntry,
  togglePatchEntry,
  toggleSkillVisibility,
  tuneProviderRouting,
  updateEscalationTicket,
  updateMcpTimeout,
  upsertCredentialKey,
  validateBlueprint,
  writeHealthSummaryProjection,
} from '../lib/index.mjs'

const __dirname = dirname(fileURLToPath(import.meta.url))
const pkgRoot = resolve(__dirname, '..')
const sandbox = mkdtempSync(join(tmpdir(), 'dsh-guard-smoke-'))

function getFreePort() {
  return new Promise((resolvePort, rejectPort) => {
    const srv = net.createServer()
    srv.unref()
    srv.on('error', rejectPort)
    srv.listen(0, '127.0.0.1', () => {
      const addr = srv.address()
      const port = typeof addr === 'object' && addr ? addr.port : 0
      srv.close((err) => {
        if (err) rejectPort(err)
        else resolvePort(port)
      })
    })
  })
}

let probeServer = null
try {
  const dshHome = join(sandbox, '.dsh')
  const agentsHome = join(sandbox, '.agents')
  const webDir = join(dshHome, 'profiles', 'web')
  const desktopDir = join(dshHome, 'profiles', 'desktop')
  const headlessDir = join(dshHome, 'profiles', 'headless')
  const customDir = join(dshHome, 'profiles', 'custom-profile')
  const fallbackPkgDir = join(dshHome, '.dsh-module-fallback', 'node_modules', 'broken-helper')
  const guardHome = join(sandbox, 'guard')
  const snapshotsDir = join(guardHome, 'Snapshots')

  mkdirSync(join(webDir, 'node_modules', 'dsh-good-plugin'), { recursive: true })
  mkdirSync(join(webDir, 'node_modules', '@scope', 'community-plugin', 'skills', 'helper'), { recursive: true })
  mkdirSync(join(desktopDir, 'node_modules'), { recursive: true })
  mkdirSync(join(headlessDir, 'node_modules'), { recursive: true })
  mkdirSync(join(customDir, 'node_modules'), { recursive: true })
  mkdirSync(fallbackPkgDir, { recursive: true })
  mkdirSync(join(snapshotsDir, 'snap-web-20261114-120000'), { recursive: true })
  mkdirSync(join(snapshotsDir, 'snap-desktop-20261114-121000'), { recursive: true })
  mkdirSync(join(dshHome, 'skills', 'my-user-skill'), { recursive: true })
  mkdirSync(join(agentsHome, 'skills', 'shared-workflow'), { recursive: true })
  mkdirSync(join(dshHome, 'prompts'), { recursive: true })

  // Spin up local loopback server for safe TCP MCP probing
  probeServer = net.createServer((sock) => {
    sock.end()
  })
  const livePort = await new Promise((resolveListen, rejectListen) => {
    probeServer.on('error', rejectListen)
    probeServer.listen(0, '127.0.0.1', () => {
      const addr = probeServer.address()
      resolveListen(addr.port)
    })
  })
  const deadPort = await getFreePort()

  // Permanent prompt metadata files (metadata stats only)
  writeFileSync(join(dshHome, 'prompt-inject.md'), 'Always keep responses concise and accurate.\n')
  writeFileSync(join(dshHome, 'MEMORY.md'), '# Project Memory\nKeep workspace clean.\n')
  writeFileSync(join(dshHome, 'prompts', 'review.md'), '# Code Review Prompt\n')

  // Writable user skills (preserve CRLF & custom keys on toggle)
  const userSkillPath = join(dshHome, 'skills', 'my-user-skill', 'SKILL.md')
  writeFileSync(
    userSkillPath,
    '---\r\nname: my-user-skill\r\ndescription: Custom user skill for verification\r\nauthor: keep-this-field\r\n---\r\n\r\n# Skill Body\r\nOriginal instructions must stay byte-exact.\r\n',
  )
  writeFileSync(
    join(agentsHome, 'skills', 'shared-workflow', 'SKILL.md'),
    '---\nname: shared-workflow\ndescription: Cross-agent workflow guide\n---\n\nWorkflow body\n',
  )

  // Valid fallback package + third-party package metadata with dsh.bundle.patch + read-only plugin skill
  writeFileSync(join(fallbackPkgDir, 'package.json'), JSON.stringify({ name: 'broken-helper', version: '1.0.0' }))
  writeFileSync(
    join(webDir, 'node_modules', '@scope', 'community-plugin', 'package.json'),
    JSON.stringify({
      name: '@scope/community-plugin',
      version: '1.2.0',
      description: 'Sample community extension',
      dsh: { bundle: { patch: './cordis.patch.yml' } },
    }),
  )
  writeFileSync(
    join(webDir, 'node_modules', '@scope', 'community-plugin', 'cordis.patch.yml'),
    '- insert:\n    id: "@scope/community-loader"\n    name: "@scope/community-plugin"\n',
  )
  writeFileSync(
    join(webDir, 'node_modules', '@scope', 'community-plugin', 'skills', 'helper', 'SKILL.md'),
    '---\nname: plugin-helper\ndescription: Bundled read-only plugin skill\n---\n\nPlugin skill body\n',
  )

  // Broken symlink/junctions: resolvable inside web, unresolvable inside desktop, ignored inside headless/custom-profile
  const deadTarget = join(sandbox, 'missing-target-dir')
  symlinkSync(deadTarget, join(webDir, 'node_modules', 'broken-helper'), process.platform === 'win32' ? 'junction' : 'dir')
  symlinkSync(deadTarget, join(desktopDir, 'node_modules', 'orphan-unresolvable'), process.platform === 'win32' ? 'junction' : 'dir')
  symlinkSync(deadTarget, join(headlessDir, 'node_modules', 'ignored-headless-broken'), process.platform === 'win32' ? 'junction' : 'dir')
  symlinkSync(deadTarget, join(customDir, 'node_modules', 'ignored-custom-broken'), process.platform === 'win32' ? 'junction' : 'dir')

  // Fake DSHGuard.exe marker in isolated sandbox (never executed)
  writeFileSync(join(guardHome, 'DSHGuard.exe'), '')

  // Snapshot manifests (desktop legacy format)
  writeFileSync(
    join(snapshotsDir, 'snap-web-20261114-120000', 'manifest.json'),
    JSON.stringify({ target: 'web', reason: 'before plugin update', createdAt: '2026-11-14T12:00:00Z', files: ['package.json', 'cordis.patch.yml'] }),
  )
  writeFileSync(
    join(snapshotsDir, 'snap-desktop-20261114-121000', 'manifest.json'),
    JSON.stringify({ target: 'desktop', reason: 'manual checkpoint', createdAt: '2026-11-14T12:10:00Z', files: ['package.json'] }),
  )

  // Web profile: bundle drift + MCP (stdio ok, stdio missing script, loopback ok, loopback dead, remote skipped) + llm-pi-ai + !!js disabled quirk
  writeFileSync(
    join(webDir, 'package.json'),
    JSON.stringify({
      dependencies: {
        '@deepseek-ai/dsh-core': '^1.0.0',
        '@gluztm/dsh-guard': '^2.4.3',
        '@scope/community-plugin': '^1.2.0',
        'dsh-good-plugin': '^1.0.0',
      },
      dsh: { bundles: { 'dsh-good-plugin': {}, 'dsh-broken-plugin': {} } },
    }),
  )
  const initialWebPatch = [
    '- id: llm-pi-ai',
    '  config:',
    '    providers:',
    '      deepseek:',
    '        displayName: DeepSeek',
    '        api: openai-completions',
    '        baseURL: https://api.deepseek.com/v1',
    '        apiKeyEnv: DEEPSEEK_API_KEY',
    '        models:',
    '          - id: deepseek-chat',
    '            name: DeepSeek Chat',
    '- id: openai-extra',
    '  apiKeyEnv: OPENAI_API_KEY',
    '  disabled: !!js false',
    '- insert:',
    '    name: "@deepseek-ai/dsh-mcp-client"',
    '    id: mcp-github',
    '    config:',
    '      serverName: github',
    '      transport: stdio',
    '      command: node',
    '- insert:',
    '    - id: mcp-local-ok',
    '      name: "@deepseek-ai/dsh-mcp-client"',
    '      config:',
    '        serverName: local-ok',
    '        transport: streamable-http',
    `        url: "http://127.0.0.1:${livePort}/mcp"`,
    '        toolCallTimeoutMs: 45000',
    '    - id: mcp-local-dead',
    '      name: "@deepseek-ai/dsh-mcp-client"',
    '      config:',
    '        serverName: local-dead',
    '        transport: streamable-http',
    `        url: "http://127.0.0.1:${deadPort}/mcp"`,
    '    - id: mcp-remote',
    '      name: "@deepseek-ai/dsh-mcp-client"',
    '      config:',
    '        serverName: remote-sse',
    '        transport: sse',
    '        url: "https://mcp.example.com/sse"',
    '    - id: mcp-missing-script',
    '      name: "@deepseek-ai/dsh-mcp-client"',
    '      config:',
    '        serverName: missing-script',
    '        transport: stdio',
    '        command: node',
    '        args:',
    '          - ./missing-entry-point.mjs',
  ].join('\n') + '\n'
  writeFileSync(join(webDir, 'cordis.patch.yml'), initialWebPatch)

  // Desktop profile: clean
  writeFileSync(
    join(desktopDir, 'package.json'),
    JSON.stringify({
      dependencies: { '@gluztm/dsh-guard': '^2.4.3' },
      dsh: { bundles: { '@gluztm/dsh-guard': {} } },
    }),
  )
  writeFileSync(join(desktopDir, 'cordis.patch.yml'), '- id: "@gluztm/dsh-guard"\n')

  // Ignored 3rd/private profile dirs: headless & custom-profile (must be completely skipped by discovery/inspection)
  writeFileSync(
    join(headlessDir, 'package.json'),
    JSON.stringify({
      dependencies: { '@gluztm/dsh-guard': '^2.4.3', '@scope/community-plugin': '^1.2.0' },
      dsh: { bundles: { '@gluztm/dsh-guard': {}, '@scope/community-plugin': {} } },
    }),
  )
  writeFileSync(join(headlessDir, 'cordis.patch.yml'), '- id: "@gluztm/dsh-guard"\n')
  writeFileSync(
    join(customDir, 'package.json'),
    JSON.stringify({
      dependencies: { '@gluztm/dsh-guard': '^2.4.3', 'custom-private-plugin': '^1.0.0' },
      dsh: { bundles: { '@gluztm/dsh-guard': {}, 'custom-private-plugin': {} } },
    }),
  )
  writeFileSync(join(customDir, 'cordis.patch.yml'), '- id: custom-loader\n  apiKeyEnv: CUSTOM_MISSING_KEY\n')

  // Official .credentials.yaml structure with records + refs + protected OAuth blob
  const secretToken = 'sk-TOP-SECRET-NEVER-LEAK-998877'
  const oauthSecret = 'oauth-secret-keep-intact-554433'
  writeFileSync(
    join(dshHome, '.credentials.yaml'),
    [
      'version: 1',
      'records:',
      '  - provider: codex',
      'refs:',
      `  DEEPSEEK_API_KEY: "${secretToken}"`,
      '  EMPTY_KEY: ""',
      `  OPENAI_ACCOUNT_WORK: |`,
      `    {"access_token":"${oauthSecret}"}`,
    ].join('\n') + '\n',
  )

  // 1. Verify single-profile host auto-detection & zero noise from headless/custom-profile/cross-profile drift
  const strictProxyTarget = {
    get(svc) {
      if (svc === 'loader') throw new Error('cannot get property "loader" without inject')
      return null
    },
    inject() {},
    effect() {},
  }
  const strictCordisProxy = new Proxy(strictProxyTarget, {
    get(target, prop) {
      if (prop === 'get' || prop === 'inject' || prop === 'effect') return target[prop]
      throw new Error(`cannot get property "${String(prop)}" without inject`)
    },
  })
  assert.equal(
    detectActiveProfile({
      ctx: strictCordisProxy,
      argv: ['node', 'C:\\app\\@deepseek-ai\\dsh-desktop-host\\lib\\index.js'],
    }),
    'desktop',
  )
  assert.equal(detectActiveProfile({ versions: { electron: '32.0.0' } }), 'desktop')
  assert.equal(detectActiveProfile({ argv: ['node', 'C:\\app\\@deepseek-ai\\dsh-desktop-host\\lib\\index.js'] }), 'desktop')
  assert.equal(detectActiveProfile({ argv: ['node', 'C:\\u\\.dsh\\profiles\\desktop\\index.js'] }), 'desktop')
  assert.equal(detectActiveProfile({ ctx: { baseDir: 'C:\\u\\.dsh\\profiles\\desktop' } }), 'desktop')
  assert.equal(detectActiveProfile({ env: { DSH_PROFILE: 'desktop' } }), 'desktop')
  assert.equal(detectActiveProfile({ env: {}, argv: ['node'], ctx: strictCordisProxy, versions: {} }), 'web')

  assert.deepEqual(discoverProfiles(dshHome), ['web', 'desktop'])
  const report = inspectHealth({ dshHome, guardHome, agentsHome, activeProfile: 'web' })
  assert.equal(report.activeProfile, 'web')
  assert.deepEqual(report.profileNames, ['web'])
  assert.equal(report.issues.some((x) => /配置漂移|依赖数量差异/.test(x)), false, 'Single-track health must never emit cross-profile drift warnings')
  assert.equal(report.healthy, false, 'Expected unhealthy due to bundle drift, broken links, and missing OPENAI_API_KEY')
  assert.ok(report.issues.some((x) => x.includes('dsh-broken-plugin')), 'Should detect bundle missing from dependencies')
  assert.equal(report.profiles.web.brokenLinkCount, 1)
  assert.deepEqual(report.credentials.missingReferencedKeys, ['OPENAI_API_KEY'])
  assert.equal(report.credentials.nonEmptyKeysCount, 2)
  assert.equal(report.providers.length, 1)
  assert.equal(report.providers[0].id, 'deepseek')
  assert.equal(report.providers[0].keyConfigured, true)
  assert.equal(report.contextAudit.profiles.length, 1)
  assert.ok(report.contextAudit.skills.total >= 3)
  assert.equal(report.contextAudit.skills.writableCount, 2)

  const desktopReport = inspectHealth({ dshHome, guardHome, agentsHome, activeProfile: 'desktop' })
  assert.equal(desktopReport.activeProfile, 'desktop')
  assert.deepEqual(desktopReport.profileNames, ['desktop'])
  assert.equal(desktopReport.issues.some((x) => /配置漂移|依赖数量差异/.test(x)), false, 'Desktop track must never emit cross-profile drift warnings')
  assert.equal(desktopReport.profiles.desktop.brokenLinkCount, 1)
  assert.equal(JSON.stringify(desktopReport).includes('dsh-broken-plugin'), false, 'Desktop track must ignore web issues')

  const communityExt = report.extensions.web.plugins.find((p) => p.name === '@scope/community-plugin')
  assert.ok(communityExt && communityExt.canToggle === true)
  assert.equal(communityExt.primaryId, '@scope/community-loader')
  assert.equal(communityExt.enabled, true)

  const mcpItem = report.extensions.web.mcpServers.find((m) => m.id === 'mcp-github')
  assert.ok(mcpItem && mcpItem.enabled === true && mcpItem.toolCallTimeoutMs === 60000)

  const reportJson = JSON.stringify(report)
  const reportText = formatHealthText(report)
  assert.equal(reportJson.includes('headless'), false, 'Ignored headless folder must not appear in report JSON')
  assert.equal(reportJson.includes('custom-profile'), false, 'Ignored custom profile must not appear in report JSON')
  assert.equal(reportJson.includes('CUSTOM_MISSING_KEY'), false, 'Ignored custom profile key must not appear in report JSON')
  assert.equal(reportJson.includes(secretToken), false, 'Secret token leaked into JSON output!')
  assert.equal(reportJson.includes(oauthSecret), false, 'OAuth secret leaked into JSON output!')
  assert.equal(reportJson.includes('998877'), false, 'Secret suffix leaked into JSON output!')
  assert.equal(reportText.includes(secretToken), false, 'Secret token leaked into text output!')
  assert.equal(report.guard.installed, true)
  assert.ok(String(report.guard.installerUrl || '').endsWith('/DSHGuard-Setup-2.4.3.exe'))

  // 1b. Missing DSHGuard.exe keeps status summary concise
  const missingGuardReport = inspectHealth({ dshHome, guardHome: join(sandbox, 'nonexistent-guard'), agentsHome, activeProfile: 'web' })
  assert.equal(missingGuardReport.guard.installed, false)
  const missingGuardText = formatHealthText(missingGuardReport)
  assert.equal(missingGuardText.includes('DSHGuard-Setup-'), false)
  assert.equal(missingGuardText.includes(secretToken), false)
  const missingOpen = openGuard({ guardHome: join(sandbox, 'nonexistent-guard'), launch: false })
  assert.equal(missingOpen.installed, false)
  assert.ok(String(missingOpen.installerUrl || '').endsWith('/DSHGuard-Setup-2.4.3.exe'))

  // 1c. Verify SSRF-safe local MCP probing (reachable loopback, dead loopback, remote skipped, missing stdio script)
  const mcpProbe = await probeMcpServers(dshHome, report.extensions, 'web')
  assert.equal(mcpProbe.total, 5)
  assert.equal(mcpProbe.results.find((r) => r.id === 'mcp-local-ok')?.status, 'reachable')
  assert.equal(mcpProbe.results.find((r) => r.id === 'mcp-local-dead')?.status, 'unreachable')
  assert.equal(mcpProbe.results.find((r) => r.id === 'mcp-remote')?.status, 'remote_skipped')
  assert.equal(mcpProbe.results.find((r) => r.id === 'mcp-remote')?.healthy, true)
  assert.equal(mcpProbe.results.find((r) => r.id === 'mcp-missing-script')?.status, 'missing_script')
  assert.ok(formatMcpProbeText(mcpProbe).includes('remote_skipped') || formatMcpProbeText(mcpProbe).includes('远端'))

  // 1d. Verify lossless MCP timeout update (both insert new key and update existing key while keeping !!js intact)
  const outOfRange = updateMcpTimeout(dshHome, 'web', 'mcp-github', 1000)
  assert.equal(outOfRange.ok, false)
  const tmAdd = updateMcpTimeout(dshHome, 'web', 'mcp-github', 120000)
  assert.equal(tmAdd.ok, true)
  assert.equal(tmAdd.toolCallTimeoutMs, 120000)
  const tmUpd = updateMcpTimeout(dshHome, 'web', 'mcp-local-ok', 90000)
  assert.equal(tmUpd.ok, true)
  assert.equal(inspectHealth({ dshHome, guardHome, activeProfile: 'web' }).extensions.web.mcpServers.find((m) => m.id === 'mcp-github')?.toolCallTimeoutMs, 120000)
  assert.equal(inspectHealth({ dshHome, guardHome, activeProfile: 'web' }).extensions.web.mcpServers.find((m) => m.id === 'mcp-local-ok')?.toolCallTimeoutMs, 90000)
  assert.ok(readFileSync(join(webDir, 'cordis.patch.yml'), 'utf8').includes('disabled: !!js false'), 'Existing !!js tag must stay untouched')

  // 1e. Verify Skills scanning, lossless visibility toggles, fingerprint conflict detection, and plugin skill read-only guard
  const skillsBefore = inspectSkills(dshHome, ['web'], { agentsHome })
  const mySkill = skillsBefore.skills.find((s) => s.id === 'user-dsh:my-user-skill')
  const roSkill = skillsBefore.skills.find((s) => s.packageName === '@scope/community-plugin')
  assert.ok(mySkill && mySkill.writable === true && mySkill.modelVisible === true && mySkill.userInvocable === true)
  assert.ok(roSkill && roSkill.writable === false)

  const roReject = toggleSkillVisibility(dshHome, roSkill.id, { modelVisible: false }, { agentsHome })
  assert.equal(roReject.ok, false)

  const skOff = toggleSkillVisibility(
    dshHome,
    mySkill.id,
    { modelVisible: false, userInvocable: false },
    { expectedFingerprint: mySkill.fingerprint, agentsHome },
  )
  assert.equal(skOff.ok, true)
  assert.equal(skOff.skill.modelVisible, false)
  assert.equal(skOff.skill.userInvocable, false)
  const rawAfterSkillOff = readFileSync(userSkillPath, 'utf8')
  assert.ok(rawAfterSkillOff.includes('\r\n'), 'CRLF line endings must be preserved')
  assert.ok(rawAfterSkillOff.includes('author: keep-this-field'))
  assert.ok(rawAfterSkillOff.includes('disable-model-invocation: true'))
  assert.ok(rawAfterSkillOff.includes('user-invocable: false'))
  assert.ok(rawAfterSkillOff.includes('Original instructions must stay byte-exact.'))

  const staleFpReject = toggleSkillVisibility(
    dshHome,
    mySkill.id,
    { modelVisible: true },
    { expectedFingerprint: mySkill.fingerprint, agentsHome },
  )
  assert.equal(staleFpReject.ok, false, 'Stale fingerprint must be rejected')

  const skOn = toggleSkillVisibility(
    dshHome,
    mySkill.id,
    { modelVisible: true, userInvocable: true },
    { expectedFingerprint: skOff.skill.fingerprint, agentsHome },
  )
  assert.equal(skOn.ok, true)
  assert.equal(skOn.skill.modelVisible, true)
  assert.equal(skOn.skill.userInvocable, true)

  // 2. Inspect snapshots baseline & snapshot pinning + auto-prune immunity
  const snapReport = inspectSnapshots({ guardHome, target: 'all', limit: 10 })
  assert.ok(snapReport.total >= 2)
  assert.ok(formatSnapshotsText(snapReport).includes('snap-web-20261114-120000'))

  const pinnedAuto = createSnapshot(dshHome, 'web', 'auto-toggle', 'pinned auto baseline')
  const pinRes = pinSnapshot(dshHome, pinnedAuto.snapshot.id, true, '2.4.3 基线')
  assert.equal(pinRes.ok, true)
  assert.equal(pinRes.pinned, true)
  const deskSnapReject = pinSnapshot(dshHome, 'snap-web-20261114-120000', true)
  assert.equal(deskSnapReject.ok, false)

  // Create 42 dummy old auto-toggle snapshots to trigger retention cleanup (keep 40 unpinned auto-*)
  for (let idx = 0; idx < 42; idx += 1) {
    const oldId = `20200101-0000${String(idx).padStart(2, '0')}-000-auto-toggle-web`
    const dir = join(dshHome, 'guard-snapshots', oldId)
    mkdirSync(dir, { recursive: true })
    writeFileSync(
      join(dir, 'manifest.json'),
      JSON.stringify({
        id: oldId,
        source: 'plugin',
        target: 'web',
        kind: 'auto-toggle',
        reason: 'old auto',
        createdAt: `2020-01-01T00:00:${String(idx).padStart(2, '0')}.000Z`,
        pinned: false,
        itemCount: 0,
        items: [],
      }),
    )
  }
  createSnapshot(dshHome, 'web', 'auto-toggle', 'trigger retention prune')
  assert.equal(existsSync(join(dshHome, 'guard-snapshots', pinnedAuto.snapshot.id, 'manifest.json')), true, 'Pinned auto snapshot must survive auto pruning')

  // 2b. Verify one-way blind-write into .credentials.yaml preserves records & protected OAuth blobs
  const protectedReject = upsertCredentialKey(dshHome, 'OPENAI_ACCOUNT_WORK', 'bad-overwrite')
  assert.equal(protectedReject.ok, false)
  const newKeyValue = 'sk-NEW-BLIND-WRITE-112233'
  const writeOk = upsertCredentialKey(dshHome, 'OPENAI_API_KEY', newKeyValue)
  assert.equal(writeOk.ok, true)
  assert.equal(JSON.stringify(writeOk).includes(newKeyValue), false, 'Blind write response must never echo secret')
  const updatedCredRaw = readFileSync(join(dshHome, '.credentials.yaml'), 'utf8')
  assert.ok(updatedCredRaw.includes('version: 1'))
  assert.ok(updatedCredRaw.includes('- provider: codex'))
  assert.ok(updatedCredRaw.includes(oauthSecret), 'Existing protected OAuth blob must stay untouched')
  assert.ok(updatedCredRaw.includes(`OPENAI_API_KEY: "${newKeyValue}"`))

  // 2c. Verify togglePatchEntry + auto pre-snapshot + self/core protection (web & desktop)
  const denySelf = togglePatchEntry(dshHome, 'web', '@gluztm/dsh-guard', true)
  assert.equal(denySelf.ok, false)
  const denyCore = togglePatchEntry(dshHome, 'web', '@deepseek-ai/dsh-core', true)
  assert.equal(denyCore.ok, false)

  const disableRes = togglePatchEntry(dshHome, 'web', '@scope/community-loader', true)
  assert.equal(disableRes.ok, true)
  assert.ok(disableRes.preSnapshotId)
  const patchAfterDisable = readFileSync(join(webDir, 'cordis.patch.yml'), 'utf8')
  assert.ok(patchAfterDisable.includes('- id: "@scope/community-loader"'))
  assert.equal(
    inspectHealth({ dshHome, guardHome, activeProfile: 'web' }).extensions.web.plugins.find((p) => p.name === '@scope/community-plugin').enabled,
    false,
  )
  const reenableRes = togglePatchEntry(dshHome, 'web', '@scope/community-loader', false)
  assert.equal(reenableRes.ok, true)
  assert.equal(
    inspectHealth({ dshHome, guardHome, activeProfile: 'web' }).extensions.web.plugins.find((p) => p.name === '@scope/community-plugin').enabled,
    true,
  )

  const desktopSnap = createSnapshot(dshHome, 'desktop', 'manual', 'desktop checkpoint')
  assert.equal(desktopSnap.ok, true)
  assert.equal(desktopSnap.snapshot.target, 'desktop')

  // 2d. Verify broken module link repair (resolvable on web, unresolvable graceful handling on desktop)
  const repairWeb = repairBrokenModuleLinks(dshHome, 'web')
  assert.equal(repairWeb.ok, true)
  assert.equal(repairWeb.allRepaired, true)
  assert.equal(repairWeb.repairedCount, 1)
  assert.equal(repairWeb.unresolvableCount, 0)
  assert.equal(existsSync(join(webDir, 'node_modules', 'broken-helper', 'package.json')), true)
  assert.equal(inspectHealth({ dshHome, guardHome, activeProfile: 'web' }).profiles.web.brokenLinkCount, 0)

  const repairDesktop = repairBrokenModuleLinks(dshHome, 'desktop')
  assert.equal(repairDesktop.ok, true)
  assert.equal(repairDesktop.allRepaired, false)
  assert.equal(repairDesktop.repairedCount, 0)
  assert.equal(repairDesktop.unresolvableCount, 1)
  assert.deepEqual(repairDesktop.unresolvedNames, ['orphan-unresolvable'])
  assert.ok(String(repairDesktop.message || '').includes('orphan-unresolvable'))

  // Verify redacted audit log never contains secret tokens
  const auditEntries = readAuditLog(dshHome, 50)
  assert.ok(auditEntries.some((a) => a.action === 'mcp.timeout'))
  assert.ok(auditEntries.some((a) => a.action === 'skill.toggle'))
  assert.ok(auditEntries.some((a) => a.action === 'snapshot.pin'))
  assert.ok(auditEntries.some((a) => a.action === 'credential.upsert'))
  const auditStr = JSON.stringify(auditEntries)
  assert.equal(auditStr.includes(secretToken), false)
  assert.equal(auditStr.includes(newKeyValue), false)

  // 2e. Verify Work Scene Manager (presets, custom CRUD, core/self protection, L0 dry-run, L2 1-snapshot + 1-audit)
  const initialScenes = listScenes(dshHome, { target: 'web', agentsHome })
  assert.equal(initialScenes.ok, true)
  assert.equal(initialScenes.builtinCount, 3)
  assert.ok(formatScenesText(initialScenes).includes('lean-coding'))
  assert.equal(saveCustomScene(dshHome, { id: 'safe-mode', name: 'Override Builtin' }, { target: 'web' }).ok, false)

  const saveSceneRes = saveCustomScene(
    dshHome,
    {
      id: 'focus-dev',
      name: 'Focus Dev',
      plugins: {
        '@scope/community-plugin': false,
        '@deepseek-ai/dsh-core': false,
        '@gluztm/dsh-guard': false,
      },
      mcpServers: { 'mcp-github': false },
      writableSkills: { [mySkill.id]: false },
    },
    { target: 'web', agentsHome },
  )
  assert.equal(saveSceneRes.ok, true)
  assert.equal(saveSceneRes.scene.plugins['@deepseek-ai/dsh-core'], undefined)
  assert.equal(saveSceneRes.scene.plugins['@gluztm/dsh-guard'], undefined)

  const previewSceneRes = previewSceneApply(dshHome, 'focus-dev', { target: 'web', agentsHome })
  assert.equal(previewSceneRes.ok, true)
  assert.equal(previewSceneRes.dryRun, true)
  assert.ok(previewSceneRes.pluginChanges.some((c) => c.name === '@scope/community-plugin' && c.targetEnabled === false))
  assert.equal(previewSceneRes.pluginChanges.some((c) => c.name === '@deepseek-ai/dsh-core'), false)
  assert.equal(previewSceneRes.pluginChanges.some((c) => c.name === '@gluztm/dsh-guard'), false)
  assert.ok(previewSceneRes.mcpChanges.some((c) => c.id === 'mcp-github' && c.targetEnabled === false))
  assert.ok(previewSceneRes.skillChanges.some((c) => c.id === mySkill.id && c.targetModelVisible === false))
  assert.equal(inspectHealth({ dshHome, guardHome, activeProfile: 'web' }).extensions.web.plugins.find((p) => p.name === '@scope/community-plugin').enabled, true)

  const snapsBeforeScene = inspectSnapshots({ dshHome, guardHome, target: 'web', limit: 100 })
  const autoSceneBefore = snapsBeforeScene.snapshots.filter((s) => s.kind === 'auto-scene').length
  const applySceneRes = applyScene(dshHome, 'focus-dev', { target: 'web', agentsHome })
  assert.equal(applySceneRes.ok, true)
  assert.ok(applySceneRes.snapshotId && applySceneRes.snapshotId.includes('auto-scene'))
  const snapsAfterScene = inspectSnapshots({ dshHome, guardHome, target: 'web', limit: 100 })
  assert.ok(snapsAfterScene.snapshots.some((s) => s.id === applySceneRes.snapshotId))
  assert.equal(snapsAfterScene.snapshots.filter((s) => s.kind === 'auto-scene').length, autoSceneBefore + 1)
  const afterSceneHealth = inspectHealth({ dshHome, guardHome, activeProfile: 'web' })
  assert.equal(afterSceneHealth.extensions.web.plugins.find((p) => p.name === '@scope/community-plugin').enabled, false)
  assert.equal(afterSceneHealth.extensions.web.mcpServers.find((m) => m.id === 'mcp-github').enabled, false)
  assert.equal(inspectSkills(dshHome, ['web'], { agentsHome }).skills.find((s) => s.id === mySkill.id).modelVisible, false)
  const sceneAuditLogs = readAuditLog(dshHome, 10)
  assert.equal(sceneAuditLogs[0].action, 'scene.apply')
  assert.equal(sceneAuditLogs[0].snapshotId, applySceneRes.snapshotId)

  const restoreFullRes = applyScene(dshHome, 'creative-full', { target: 'web', agentsHome })
  assert.equal(restoreFullRes.ok, true)
  assert.equal(inspectHealth({ dshHome, guardHome, activeProfile: 'web' }).extensions.web.plugins.find((p) => p.name === '@scope/community-plugin').enabled, true)
  assert.equal(inspectSkills(dshHome, ['web'], { agentsHome }).skills.find((s) => s.id === mySkill.id).modelVisible, true)
  assert.equal(deleteCustomScene(dshHome, 'lean-coding').ok, false)
  assert.equal(deleteCustomScene(dshHome, 'focus-dev').ok, true)

  // 2f. Verify Explicit On-Demand web <-> desktop Diff & Lossless YAML Sync (preserving !!js & custom desktop entries)
  writeFileSync(
    join(desktopDir, 'cordis.patch.yml'),
    [
      '- id: "@gluztm/dsh-guard"',
      '- id: desktop-custom-only',
      '  disabled: !!js false',
    ].join('\n') + '\n',
  )
  writeFileSync(
    join(webDir, 'cordis.patch.yml'),
    `${readFileSync(join(webDir, 'cordis.patch.yml'), 'utf8')}- id: permission\n  # preserve-perm-comment\n  disabled: !!js false\n  config:\n    mode: strict\n`,
  )
  const diffBefore = inspectProfileDiff(dshHome, { source: 'web', target: 'desktop' })
  assert.equal(diffBefore.ok, true)
  assert.equal(diffBefore.inSync, false)
  assert.ok(diffBefore.sections.find((s) => s.section === 'llm-providers').syncableCount >= 1)
  assert.ok(diffBefore.sections.find((s) => s.section === 'mcp-servers').syncableCount >= 1)
  assert.ok(diffBefore.sections.find((s) => s.section === 'permissions').syncableCount >= 1)
  assert.ok(formatProfileDiffText(diffBefore).includes('按需配置比对'))

  const syncDry = syncProfileSections(dshHome, { source: 'web', target: 'desktop', dryRun: true })
  assert.equal(syncDry.ok, true)
  assert.equal(syncDry.dryRun, true)
  assert.ok(syncDry.changeCount >= 3)
  assert.equal(readFileSync(join(desktopDir, 'cordis.patch.yml'), 'utf8').includes('permission'), false)

  const syncReal = syncProfileSections(dshHome, { source: 'web', target: 'desktop' })
  assert.equal(syncReal.ok, true)
  assert.ok(syncReal.snapshotId && syncReal.snapshotId.includes('auto-sync'))
  const syncedDesktopYml = readFileSync(join(desktopDir, 'cordis.patch.yml'), 'utf8')
  assert.ok(syncedDesktopYml.includes('disabled: !!js false'), 'Sync must preserve !!js YAML tags losslessly')
  assert.ok(syncedDesktopYml.includes('# preserve-perm-comment'), 'Sync must preserve inline YAML comments')
  assert.ok(syncedDesktopYml.includes('desktop-custom-only'), 'Sync merge must preserve target-only custom entries')
  assert.equal(syncedDesktopYml.includes(secretToken), false)
  const diffAfter = inspectProfileDiff(dshHome, { source: 'web', target: 'desktop' })
  assert.equal(diffAfter.inSync, true)
  assert.equal(readAuditLog(dshHome, 10)[0].action, 'profile.sync')

  // 2g. Verify Storage Heatmap & Reversible Recycle (skipping .credentials.yaml.bak-*) + Redacted Log Radar
  mkdirSync(join(dshHome, 'cache'), { recursive: true })
  writeFileSync(join(dshHome, 'cache', 'index.tmp'), 'cached-payload-12345')
  writeFileSync(join(webDir, 'cordis.patch.yml.bak-20261124'), '# non-sensitive yaml bak\n')
  writeFileSync(join(webDir, '.credentials.yaml.bak-keep'), 'secret: never-move-me\n')
  writeFileSync(join(dshHome, '.credentials.yaml.bak-root'), 'secret: never-move-root\n')

  const storageReport = inspectStorageHygiene(dshHome)
  assert.equal(storageReport.ok, true)
  assert.ok(storageReport.skippedSensitiveCount >= 2)
  assert.ok(formatStorageHygieneText(storageReport).includes('存储占用热点'))

  const planRes = planStorageCleanup(dshHome, { buckets: ['cache', 'profile-bak'], minAgeDays: 0 })
  assert.equal(planRes.ok, true)
  assert.equal(planRes.itemCount, 2)
  assert.equal(JSON.stringify(planRes).includes('never-move'), false)
  assert.equal(JSON.stringify(planRes).includes('.credentials'), false)

  const recycleRes = executeStorageCleanup(dshHome, { buckets: ['cache', 'profile-bak'], minAgeDays: 0 })
  assert.equal(recycleRes.ok, true)
  assert.equal(recycleRes.movedCount, 2)
  assert.equal(existsSync(join(dshHome, 'cache', 'index.tmp')), false)
  assert.equal(existsSync(join(webDir, 'cordis.patch.yml.bak-20261124')), false)
  assert.equal(existsSync(join(webDir, '.credentials.yaml.bak-keep')), true, 'Sensitive backup MUST never be moved')
  assert.equal(existsSync(join(dshHome, '.credentials.yaml.bak-root')), true, 'Root sensitive backup MUST never be moved')
  assert.equal(listRecycleBatches(dshHome).length >= 1, true)

  const restoreRecycleRes = restoreRecycleBatch(dshHome, recycleRes.batchId)
  assert.equal(restoreRecycleRes.ok, true)
  assert.equal(restoreRecycleRes.restoredCount, 2)
  assert.equal(existsSync(join(dshHome, 'cache', 'index.tmp')), true)
  assert.equal(existsSync(join(webDir, 'cordis.patch.yml.bak-20261124')), true)

  const dshLogsDir = join(dshHome, 'logs')
  const fakeDesktopLogsDir = join(sandbox, 'desktop-logs')
  mkdirSync(dshLogsDir, { recursive: true })
  mkdirSync(fakeDesktopLogsDir, { recursive: true })
  const nowIsoLog = new Date().toISOString()
  writeFileSync(
    join(dshLogsDir, 'host.log'),
    [
      '--- error ---',
      `${nowIsoLog} [mcp-client] ERROR connect ECONNREFUSED sk-test-secret-abcdef1234 Bearer tok-xyz-998877 ${dshHome}`,
      `${nowIsoLog} [mcp-client] ERROR connect ECONNREFUSED sk-test-secret-abcdef1234 Bearer tok-xyz-998877 ${dshHome}`,
      `${nowIsoLog} WARN [runtime] slow fallback timeout`,
    ].join('\n') + '\n',
  )
  writeFileSync(join(fakeDesktopLogsDir, 'crash-1-host.log'), `${nowIsoLog} Error: dsh desktop host exited with 1: no adapter registered\n`)

  const radarRes = inspectLogRadar(dshHome, { hours: 24, dshLogsDir, desktopLogsDir: fakeDesktopLogsDir })
  assert.equal(radarRes.ok, true)
  assert.equal(radarRes.errorCount, 3)
  assert.equal(radarRes.warnCount, 1)
  assert.equal(radarRes.uniqueCount, 3)
  const radarStr = JSON.stringify(radarRes)
  assert.equal(radarStr.includes('sk-test-secret-abcdef1234'), false, 'Log radar must redact API keys')
  assert.equal(radarStr.includes('tok-xyz-998877'), false, 'Log radar must redact Bearer tokens')
  assert.equal(radarStr.includes('--- error ---'), false, 'Log radar should skip boilerplate header separators')
  assert.equal(redactLogLine(`api_key=abc123456 at ${sandbox}`).includes('abc123456'), false)
  assert.ok(formatLogRadarText(radarRes).includes('日志异常雷达'))

  // 2d. Verify Phase 3: Model Routing Matrix + Security Baseline + Sanitized Blueprint
  const routingSandbox = join(sandbox, 'routing-dsh')
  const rWebDir = join(routingSandbox, 'profiles', 'web')
  const rDesktopDir = join(routingSandbox, 'profiles', 'desktop')
  mkdirSync(join(rWebDir, 'node_modules'), { recursive: true })
  mkdirSync(join(rDesktopDir, 'node_modules'), { recursive: true })
  mkdirSync(join(routingSandbox, 'skills', 'portable-skill'), { recursive: true })
  writeFileSync(
    join(routingSandbox, 'skills', 'portable-skill', 'SKILL.md'),
    '---\nname: portable-skill\ndescription: Portable skill\n---\n\nBody\n',
  )
  writeFileSync(
    join(routingSandbox, '.credentials.yaml'),
    [
      'version: 1',
      'refs:',
      '  ANTHROPIC_API_KEY: "sk-ant-never-read-12345678"',
      '  OPENAI_API_KEY: "sk-oai-never-read-12345678"',
      '  ORPHAN_UNUSED_KEY: "sk-orphan-never-read-999999"',
      '  OPENAI_ACCOUNT_PERSONAL: |',
      '    {"token":"oauth-never-orphan"}',
    ].join('\n') + '\n',
  )
  writeFileSync(join(routingSandbox, '.credentials.yaml.bak-old'), 'refs:\n  OLD_KEY: "sk-old"\n')
  writeFileSync(
    join(rWebDir, 'package.json'),
    JSON.stringify({
      dependencies: {
        '@deepseek-ai/dsh-core': '^1.0.0',
        '@gluztm/dsh-guard': '^2.6.0',
        'local-dev-plugin': 'link:D:/some/local/path',
        'portable-ext': '^2.1.0',
      },
      dsh: { profile: { bundles: ['@deepseek-ai/dsh-base', '@gluztm/dsh-guard'] } },
    }),
  )
  // Same-indent models (web style) + suffix warnings + insecure http + permission + webserver 0.0.0.0 + local-path MCP
  writeFileSync(
    join(rWebDir, 'cordis.patch.yml'),
    [
      '- id: ui-settings-account',
      '  name: "@deepseek-ai/dsh-client-ui-settings-account"',
      '  config:',
      '    developerTools: true',
      '- id: webServer',
      '  name: "@deepseek-ai/dsh-host-webserver"',
      '  config:',
      '    host: 0.0.0.0',
      '- id: permission',
      '  name: "@deepseek-ai/dsh-permission-presets"',
      '  config:',
      '    presets:',
      '      workspace-write:',
      '        sandbox: workspace-write',
      '        approval: ask',
      '      danger-full-access:',
      '        sandbox: danger-full-access',
      '        approval: never',
      '    defaultPreset: danger-full-access',
      '- id: llm-pi-ai',
      '  config:',
      '    providers:',
      '      relay-claude:',
      '        displayName: Relay Claude',
      '        apiKeyEnv: ANTHROPIC_API_KEY',
      '        api: anthropic-messages',
      '        baseURL: "https://relay.example.com/v1"',
      '        models:',
      '        - id: claude-sonnet-5-5',
      '          name: Claude Sonnet 5.5',
      '          input:',
      '          - text',
      '          - image',
      '        - id: claude-haiku-5-5',
      '          name: Claude Haiku 5.5',
      '      local-oai:',
      '        displayName: Relay OpenAI',
      '        apiKeyEnv: OPENAI_API_KEY',
      '        api: openai-completions',
      '        baseURL: "http://relay.example.com/v1/chat/completions"',
      '        models:',
      '          - id: gpt-6-astra',
      '            name: GPT-6 Astra',
      '- insert:',
      '    id: mcp-local-tool',
      '    name: "@deepseek-ai/dsh-mcp-client"',
      '    config:',
      '      serverName: local-tool',
      '      transport: stdio',
      '      command: node',
      '      args:',
      '        - "C:\\\\Users\\\\Demo\\\\my-mcp\\\\server.mjs"',
      '      env:',
      '        MCP_SECRET_TOKEN: "${env:MCP_SECRET_TOKEN}"',
      '- insert:',
      '    id: mcp-remote-test',
      '    name: "@deepseek-ai/dsh-mcp-client"',
      '    config:',
      '      serverName: remote-test',
      '      transport: sse',
      '      url: "https://mcp.example.com/sse"',
    ].join('\n') + '\n',
  )
  writeFileSync(
    join(rDesktopDir, 'package.json'),
    JSON.stringify({
      dependencies: { '@deepseek-ai/dsh-core': '^1.0.0', '@gluztm/dsh-guard': '^2.6.0' },
      dsh: { profile: { bundles: ['@deepseek-ai/dsh-base', '@gluztm/dsh-guard'] } },
    }),
  )
  writeFileSync(join(rDesktopDir, 'cordis.patch.yml'), '- id: "@gluztm/dsh-guard"\n')

  const routingRep = inspectModelRouting(routingSandbox, { target: 'web' })
  assert.equal(routingRep.ok, true)
  assert.equal(routingRep.summary.providerCount, 2)
  assert.equal(routingRep.summary.activeModels, 3)
  assert.equal(routingRep.orphanCredentialKeys.length, 1)
  assert.equal(routingRep.orphanCredentialKeys[0].key, 'ORPHAN_UNUSED_KEY')
  assert.equal(routingRep.orphanCredentialKeys.some((k) => k.key === 'OPENAI_ACCOUNT_PERSONAL'), false, 'Protected OAuth block must never be marked orphan')
  const claudeProv = routingRep.providers.find((p) => p.id === 'relay-claude')
  const oaiProv = routingRep.providers.find((p) => p.id === 'local-oai')
  assert.ok(claudeProv.checks.some((c) => c.code === 'anthropic_v1_suffix'))
  assert.ok(oaiProv.checks.some((c) => c.code === 'openai_completions_suffix'))
  assert.ok(oaiProv.checks.some((c) => c.code === 'insecure_http_url'))
  assert.equal(JSON.stringify(routingRep).includes('sk-ant-never-read'), false)
  assert.ok(formatRoutingText(routingRep).includes('模型路由健康矩阵'))

  // Toggle single model via lossless in-place comment, protect last active model, then re-enable
  const toggleLastRefused = toggleModelEntry(routingSandbox, {
    target: 'web',
    providerId: 'local-oai',
    modelId: 'gpt-6-astra',
    disabled: true,
  })
  assert.equal(toggleLastRefused.ok, false, 'Must refuse disabling the last active model')

  const toggleDry = toggleModelEntry(routingSandbox, {
    target: 'web',
    providerId: 'relay-claude',
    modelId: 'claude-haiku-5-5',
    disabled: true,
    dryRun: true,
  })
  assert.equal(toggleDry.ok, true)
  assert.equal(toggleDry.dryRun, true)

  const beforeModelToggle = readFileSync(join(rWebDir, 'cordis.patch.yml'), 'utf8')
  const toggleOff = toggleModelEntry(routingSandbox, {
    target: 'web',
    providerId: 'relay-claude',
    modelId: 'claude-haiku-5-5',
    disabled: true,
  })
  assert.equal(toggleOff.ok, true)
  assert.ok(toggleOff.preSnapshotId)
  const afterOffRouting = inspectModelRouting(routingSandbox, { target: 'web' })
  const claudeAfterOff = afterOffRouting.providers.find((p) => p.id === 'relay-claude')
  assert.equal(claudeAfterOff.activeModelCount, 1)
  assert.equal(claudeAfterOff.disabledModelCount, 1)
  assert.equal(claudeAfterOff.models.find((m) => m.id === 'claude-haiku-5-5').disabled, true)

  const toggleOn = toggleModelEntry(routingSandbox, {
    target: 'web',
    providerId: 'relay-claude',
    modelId: 'claude-haiku-5-5',
    disabled: false,
  })
  assert.equal(toggleOn.ok, true)
  assert.equal(readFileSync(join(rWebDir, 'cordis.patch.yml'), 'utf8'), beforeModelToggle, 'Re-enabling model must restore bytes identically')

  // Tune reasoning & cacheRetention, then clear back to default
  const tuneSet = tuneProviderRouting(routingSandbox, {
    target: 'web',
    providerId: 'relay-claude',
    reasoning: 'high',
    cacheRetention: 'long',
  })
  assert.equal(tuneSet.ok, true)
  assert.equal(tuneSet.reasoning, 'high')
  assert.equal(tuneSet.cacheRetention, 'long')
  const tunedMatrix = inspectModelRouting(routingSandbox, { target: 'web' })
  const tunedClaude = tunedMatrix.providers.find((p) => p.id === 'relay-claude')
  assert.equal(tunedClaude.reasoning, 'high')
  assert.equal(tunedClaude.cacheRetention, 'long')

  const tuneClear = tuneProviderRouting(routingSandbox, {
    target: 'web',
    providerId: 'relay-claude',
    reasoning: 'default',
    cacheRetention: 'default',
  })
  assert.equal(tuneClear.ok, true)
  assert.equal(tuneClear.reasoning, '')
  assert.equal(tuneClear.cacheRetention, '')

  // Security baseline audit
  const baseRep = inspectSecurityBaseline(routingSandbox, { target: 'web' })
  assert.equal(baseRep.ok, true)
  assert.equal(baseRep.posture, 'review-needed')
  assert.ok(baseRep.counts.high >= 2)
  assert.ok(baseRep.checks.some((c) => c.code === 'perm_full_access_never'))
  assert.ok(baseRep.checks.some((c) => c.code === 'webserver_bind_all'))
  assert.ok(baseRep.checks.some((c) => c.code === 'developer_tools_enabled'))
  assert.ok(baseRep.checks.some((c) => c.code === 'creds_bak_files'))
  assert.equal(JSON.stringify(baseRep).includes('D:/some/local/path'), false, 'Baseline must never leak local link paths')
  assert.ok(formatBaselineText(baseRep).includes('宿主安全基线体检'))

  // Sanitized blueprint export, validation, dry-run preview & guided import into desktop profile
  const expRes = exportSanitizedBlueprint(routingSandbox, { target: 'web', saveToFile: true })
  assert.equal(expRes.ok, true)
  assert.ok(expRes.savedPath && existsSync(expRes.savedPath))
  const bpStr = JSON.stringify(expRes.blueprint)
  assert.equal(expRes.blueprint.sanitized, true)
  assert.equal(expRes.blueprint.packageManifest.dependencies['local-dev-plugin'], '<LOCAL_LINK_REDACTED>')
  assert.equal(bpStr.includes('sk-ant-never-read'), false)
  assert.equal(bpStr.includes('D:/some/local/path'), false)
  assert.equal(bpStr.includes('Users\\\\Demo'), false)
  assert.ok(bpStr.includes('<LOCAL_PATH>/server.mjs'))
  assert.ok(expRes.blueprint.requiredEnvKeys.includes('MCP_SECRET_TOKEN'))

  const badBp = { ...expRes.blueprint, providers: [{ id: 'evil', apiKey: 'sk-leak-12345678901234' }] }
  assert.equal(validateBlueprint(badBp).valid, false, 'Blueprint with literal apiKey must be rejected')

  const planBp = planBlueprintImport(routingSandbox, expRes.blueprint, { target: 'desktop' })
  assert.equal(planBp.ok, true)
  assert.equal(planBp.providers.add.length, 2)
  assert.equal(planBp.mcpServers.add.length, 2)
  assert.ok(planBp.mcpServers.placeholderDisabled.includes('mcp-local-tool'))
  assert.equal(planBp.permissions.willChange, true)
  assert.ok(planBp.missingDependencies.some((d) => d.name === 'portable-ext'))
  assert.ok(planBp.missingCredentials.includes('MCP_SECRET_TOKEN'))
  assert.ok(formatBlueprintPlanText(planBp).includes('环境蓝图预检'))

  const impBp = applyBlueprintImport(routingSandbox, expRes.blueprint, { target: 'desktop' })
  assert.equal(impBp.ok, true)
  assert.equal(impBp.applied, true)
  assert.ok(impBp.preSnapshotId)
  const importedDesktopExt = inspectHealth({ dshHome: routingSandbox, activeProfile: 'desktop' }).extensions.desktop
  const importedLocalMcp = importedDesktopExt.mcpServers.find((m) => m.id === 'mcp-local-tool')
  assert.ok(importedLocalMcp && importedLocalMcp.disabled === true, 'MCP with <LOCAL_PATH> must import disabled by default')
  const importedDesktopRouting = inspectModelRouting(routingSandbox, { target: 'desktop' })
  assert.equal(importedDesktopRouting.providers.length, 2)

  // 3. Verify Cordis apply(ctx) plugin wiring (13 tools, /guard command, 29 webServer HTTP routes)
  const registeredTools = []
  const registeredCommands = []
  const registeredRoutes = []
  const disposerCallbacks = []
  let mockRejection = 0
  const runEffect = (fn) => {
    const cleanup = typeof fn === 'function' ? fn() : null
    if (typeof cleanup === 'function') disposerCallbacks.push(cleanup)
    return () => {}
  }
  const mockCtxBase = {
    get(svc) {
      if (svc === 'connection') {
        return { requestRejection: () => mockRejection }
      }
      if (svc === 'loader' || svc === 'root') {
        throw new Error(`cannot get service "${svc}" without inject`)
      }
      return null
    },
    inject(deps, cb) {
      if (deps.includes('tools')) {
        cb({
          tools: { register: (def) => { registeredTools.push(def); return () => {} } },
          effect: runEffect,
        })
      }
      if (deps.includes('commands')) {
        cb({
          commands: { register: (cmd) => { registeredCommands.push(cmd); return () => {} } },
          effect: runEffect,
        })
      }
      if (deps.includes('webServer')) {
        cb({
          webServer: { register: (route) => { registeredRoutes.push(route); return () => {} } },
          effect: runEffect,
        })
      }
    },
  }
  const mockCtx = new Proxy(mockCtxBase, {
    get(target, prop) {
      if (prop === 'get' || prop === 'inject' || prop === 'effect') return target[prop]
      throw new Error(`cannot get property "${String(prop)}" without inject`)
    },
  })
  apply(mockCtx)
  assert.deepEqual(
    registeredTools.map((t) => t.name).sort(),
    [
      'dsh_guard_backup',
      'dsh_guard_blueprint',
      'dsh_guard_change_plan',
      'dsh_guard_context_audit',
      'dsh_guard_escalation_ticket',
      'dsh_guard_health_summary',
      'dsh_guard_log_radar',
      'dsh_guard_mcp_probe',
      'dsh_guard_model_routing',
      'dsh_guard_open',
      'dsh_guard_profile_diff',
      'dsh_guard_scenes',
      'dsh_guard_security_baseline',
      'dsh_guard_snapshots',
      'dsh_guard_status',
      'dsh_guard_storage_audit',
    ],
  )
  // Enforce strict @deepseek-ai/dsh-tools output JSON Schema subset on all 16 registered tools
  for (const toolDef of registeredTools) {
    const schema = toolDef?.output?.schema
    assert.ok(schema && schema.type === 'object', `${toolDef.name} must define object output schema`)
    assert.equal(schema.additionalProperties, false, `${toolDef.name} output schema must set additionalProperties: false`)
    for (const [propName, propDef] of Object.entries(schema.properties || {})) {
      assert.equal(propDef.required, true, `${toolDef.name}.${propName} must carry required: true`)
    }
  }
  assert.deepEqual(registeredCommands.map((c) => c.name), ['guard'])
  assert.deepEqual(
    registeredRoutes.map((r) => r.path).sort(),
    [
      '/api/dsh-guard/baseline',
      '/api/dsh-guard/blueprint/export',
      '/api/dsh-guard/blueprint/import',
      '/api/dsh-guard/blueprint/preview',
      '/api/dsh-guard/contract/plans',
      '/api/dsh-guard/contract/plans/approve',
      '/api/dsh-guard/contract/plans/cancel',
      '/api/dsh-guard/contract/plans/create',
      '/api/dsh-guard/contract/summary',
      '/api/dsh-guard/contract/tickets',
      '/api/dsh-guard/contract/tickets/create',
      '/api/dsh-guard/contract/tickets/update',
      '/api/dsh-guard/credential-key',
      '/api/dsh-guard/logs/radar',
      '/api/dsh-guard/mcp/probe',
      '/api/dsh-guard/mcp/timeout',
      '/api/dsh-guard/open',
      '/api/dsh-guard/overview',
      '/api/dsh-guard/profile-diff',
      '/api/dsh-guard/profile-sync',
      '/api/dsh-guard/repair-links',
      '/api/dsh-guard/routing',
      '/api/dsh-guard/routing/model-toggle',
      '/api/dsh-guard/routing/tune',
      '/api/dsh-guard/scenes',
      '/api/dsh-guard/scenes/apply',
      '/api/dsh-guard/scenes/delete',
      '/api/dsh-guard/scenes/preview',
      '/api/dsh-guard/scenes/save',
      '/api/dsh-guard/skills/toggle',
      '/api/dsh-guard/snapshots/create',
      '/api/dsh-guard/snapshots/pin',
      '/api/dsh-guard/snapshots/restore-config',
      '/api/dsh-guard/storage',
      '/api/dsh-guard/storage/recycle',
      '/api/dsh-guard/storage/restore',
      '/api/dsh-guard/toggle-entry',
    ],
  )

  function invokeMockHttp(routePath, method = 'GET', jsonBody = undefined) {
    return new Promise((resolvePromise) => {
      const pathname = routePath.split('?')[0]
      const route = registeredRoutes.find((r) => r.path === pathname)
      assert.ok(route, `Route ${pathname} should be registered`)
      const headers = {}
      const req = new EventEmitter()
      req.method = method
      req.url = routePath
      req.headers = {}
      const res = {
        statusCode: 200,
        setHeader(k, v) { headers[String(k).toLowerCase()] = v },
        end(body = '') {
          resolvePromise({ statusCode: res.statusCode, headers, body, json: body ? JSON.parse(body) : null })
        },
      }
      Promise.resolve(route.handler(req, res))
      queueMicrotask(() => {
        if (jsonBody !== undefined) {
          req.emit('data', Buffer.from(JSON.stringify(jsonBody), 'utf8'))
        }
        req.emit('end')
      })
    })
  }

  const prevDshHome = process.env.DSH_HOME
  const prevGuardHome = process.env.DSHGUARD_HOME
  const prevAppData = process.env.APPDATA
  const prevXdgConfig = process.env.XDG_CONFIG_HOME
  process.env.DSH_HOME = dshHome
  process.env.DSHGUARD_HOME = guardHome
  process.env.APPDATA = sandbox
  process.env.XDG_CONFIG_HOME = sandbox
  try {
    const toolStatus = await registeredTools.find((t) => t.name === 'dsh_guard_status').execute({})
    assert.equal(toolStatus.summary.includes(secretToken), false)
    const toolCtxAudit = await registeredTools.find((t) => t.name === 'dsh_guard_context_audit').execute({ target: 'web' })
    assert.ok(toolCtxAudit.estimatedBaseTokens > 0 && toolCtxAudit.summary.includes('上下文体检'))
    const toolMcpProbe = await registeredTools.find((t) => t.name === 'dsh_guard_mcp_probe').execute({ target: 'web' })
    assert.equal(toolMcpProbe.total, 5)
    assert.ok(toolMcpProbe.summary.includes('MCP 探活'))

    const toolBackup = await registeredTools.find((t) => t.name === 'dsh_guard_backup').execute({ target: 'web', reason: 'tool test' })
    assert.equal(toolBackup.ok, true)
    assert.equal(existsSync(join(dshHome, 'guard-snapshots', toolBackup.snapshotId, '.credentials.yaml')), false, 'Snapshots MUST NEVER copy .credentials.yaml!')

    const toolSnaps = await registeredTools.find((t) => t.name === 'dsh_guard_snapshots').execute({ limit: 15 })
    assert.ok(toolSnaps.total >= 3)
    const toolOpen = await registeredTools.find((t) => t.name === 'dsh_guard_open').execute({ launch: false })
    assert.equal(toolOpen.installed, process.platform === 'win32')
    assert.equal(toolOpen.launched, false)

    const toolScenes = await registeredTools.find((t) => t.name === 'dsh_guard_scenes').execute({ action: 'list', target: 'web' })
    assert.equal(toolScenes.ok, true)
    assert.ok(toolScenes.summary.includes('lean-coding'))

    const toolDiff = await registeredTools.find((t) => t.name === 'dsh_guard_profile_diff').execute({ source: 'web', target: 'desktop' })
    assert.equal(toolDiff.inSync, true)

    const toolStorage = await registeredTools.find((t) => t.name === 'dsh_guard_storage_audit').execute({ action: 'inspect' })
    assert.equal(toolStorage.ok, true)
    assert.ok(toolStorage.summary.includes('存储占用热点'))

    const toolRadar = await registeredTools.find((t) => t.name === 'dsh_guard_log_radar').execute({ hours: 24 })
    assert.equal(toolRadar.errorCount, 2)
    assert.equal(toolRadar.warnCount, 1)

    const toolRouting = await registeredTools.find((t) => t.name === 'dsh_guard_model_routing').execute({ action: 'inspect', target: 'web' })
    assert.equal(toolRouting.ok, true)
    assert.equal(toolRouting.providerCount, 1)

    const toolBaseline = await registeredTools.find((t) => t.name === 'dsh_guard_security_baseline').execute({ target: 'web' })
    assert.equal(toolBaseline.ok, true)
    assert.ok(toolBaseline.posture)

    const toolBlueprintExp = await registeredTools.find((t) => t.name === 'dsh_guard_blueprint').execute({ action: 'export', target: 'web' })
    assert.equal(toolBlueprintExp.ok, true)
    assert.ok(toolBlueprintExp.summary.includes('dsh-guard-sanitized-blueprint'))
    const toolBlueprintPrev = await registeredTools.find((t) => t.name === 'dsh_guard_blueprint').execute({
      action: 'preview',
      target: 'desktop',
      blueprintJson: toolBlueprintExp.summary,
    })
    assert.equal(toolBlueprintPrev.ok, true)

    // Phase 4 Governance Contract direct & Agent tool tests
    const projWrite = writeHealthSummaryProjection(dshHome, { target: 'web' })
    assert.equal(projWrite.ok, true)
    assert.equal(projWrite.summary.kind, 'dsh-guard-health-summary')
    const projStr = JSON.stringify(projWrite.summary)
    assert.equal(projStr.includes(dshHome), false, 'health-summary.json must never embed absolute dshHome path')
    assert.equal(projStr.includes(secretToken), false, 'health-summary.json must never embed secrets')
    const projRead = readHealthSummaryProjection(dshHome)
    assert.equal(projRead.ok, true)
    assert.equal(projRead.summary.companionVersion, '2.7.0')

    const planCreated = createChangePlan(dshHome, {
      operation: 'scene-apply',
      target: 'web',
      params: { sceneId: 'lean-coding' },
      reason: 'smoke plan approve',
    })
    assert.equal(planCreated.ok, true)
    assert.equal(planCreated.plan.status, 'pending')
    const planApproved = approveAndExecuteChangePlan(dshHome, planCreated.plan.planId, { approvedBy: 'smoke' })
    assert.equal(planApproved.ok, true)
    assert.equal(planApproved.plan.status, 'executed')
    assert.ok(planApproved.rollbackSnapshotId, 'Executed L2 plan must carry rollbackSnapshotId')
    const planReapprove = approveAndExecuteChangePlan(dshHome, planCreated.plan.planId, { approvedBy: 'smoke' })
    assert.equal(planReapprove.ok, false, 'Re-approving executed plan must fail')

    const planToCancel = createChangePlan(dshHome, { operation: 'repair-links', target: 'web', reason: 'smoke cancel' })
    assert.equal(planToCancel.ok, true)
    const planCancelled = cancelChangePlan(dshHome, planToCancel.plan.planId, { cancelledBy: 'smoke' })
    assert.equal(planCancelled.ok, true)
    assert.equal(planCancelled.plan.status, 'cancelled')

    const suggRes = suggestEscalationTickets(dshHome, { target: 'web' })
    assert.equal(suggRes.ok, true)
    const tktCreated = createEscalationTicket(dshHome, {
      category: 'process-unlock',
      priority: 'high',
      target: 'web',
      title: `Unlock ${dshHome}/profiles/web/node_modules with token ${secretToken}`,
    })
    assert.equal(tktCreated.ok, true)
    assert.equal(tktCreated.ticket.title.includes(dshHome), false, 'Ticket title must redact local dshHome path')
    assert.equal(tktCreated.ticket.title.includes(secretToken), false, 'Ticket title must redact secrets')
    const tktDup = createEscalationTicket(dshHome, {
      category: 'process-unlock',
      priority: 'high',
      target: 'web',
      title: tktCreated.ticket.title,
    })
    assert.equal(tktDup.deduplicated, true)
    const tktResolved = updateEscalationTicket(dshHome, tktCreated.ticket.ticketId, {
      status: 'resolved',
      resolutionNote: 'smoke closed',
    })
    assert.equal(tktResolved.ok, true)
    assert.equal(tktResolved.ticket.status, 'resolved')

    const toolSummary = await registeredTools.find((t) => t.name === 'dsh_guard_health_summary').execute({ target: 'web', write: true })
    assert.equal(toolSummary.ok, true)
    assert.ok(toolSummary.summary.includes('态势投影'))

    const toolPlanCreate = await registeredTools.find((t) => t.name === 'dsh_guard_change_plan').execute({
      action: 'create',
      target: 'web',
      operation: 'repair-links',
      reason: 'tool test plan',
    })
    assert.equal(toolPlanCreate.ok, true)
    const toolPlanCancel = await registeredTools.find((t) => t.name === 'dsh_guard_change_plan').execute({
      action: 'cancel',
      planId: toolPlanCreate.planId,
    })
    assert.equal(toolPlanCancel.ok, true)

    const toolTicketList = await registeredTools.find((t) => t.name === 'dsh_guard_escalation_ticket').execute({ action: 'list' })
    assert.equal(toolTicketList.ok, true)

    // Test slash command subcommands
    const guardCmd = registeredCommands[0]
    const cmdCtxOut = await guardCmd.handler({ rawInput: 'context' })
    assert.equal(cmdCtxOut.kind, 'success')
    const cmdMcpOut = await guardCmd.handler({ rawInput: 'mcp web' })
    assert.equal(cmdMcpOut.kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'scenes web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'diff web desktop' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'storage' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'logs 24' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'routing web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'baseline web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'blueprint web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'summary web' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'plans' })).kind, 'success')
    assert.equal((await guardCmd.handler({ rawInput: 'tickets' })).kind, 'success')

    // Mutate cordis.patch.yml then verify HTTP snapshot diff + pin + config restore!
    const customMarker = '# modified-after-snapshot'
    writeFileSync(join(webDir, 'cordis.patch.yml'), `${readFileSync(join(webDir, 'cordis.patch.yml'), 'utf8')}${customMarker}\n`)

    const httpOverview = await invokeMockHttp('/api/dsh-guard/overview', 'GET')
    assert.equal(httpOverview.statusCode, 200)
    assert.equal(httpOverview.json.ok, true)
    assert.equal(httpOverview.json.version, '2.7.0')
    assert.ok(httpOverview.json.contractSummary && typeof httpOverview.json.contractSummary.pendingPlans === 'number')
    assert.ok(httpOverview.json.routingSummary && httpOverview.json.routingSummary.providerCount === 1)
    assert.ok(httpOverview.json.baselineSummary && httpOverview.json.baselineSummary.posture)
    assert.ok(httpOverview.json.sceneCount >= 3)
    assert.equal(httpOverview.json.logRadarSummary.errorCount, 2)
    assert.equal(httpOverview.json.activeProfile, 'web')
    assert.deepEqual(httpOverview.json.health.profileNames, ['web'])
    assert.equal(httpOverview.body.includes('headless'), false, 'Overview must not expose ignored headless folder')
    assert.equal(httpOverview.body.includes('custom-profile'), false, 'Overview must not expose ignored custom profile')
    assert.equal(httpOverview.body.includes(secretToken), false, 'Secret leaked via HTTP overview!')
    assert.equal(httpOverview.body.includes(newKeyValue), false, 'Written key leaked via HTTP overview!')
    const modifiedSnap = httpOverview.json.snapshots.snapshots.find((s) => s.id === toolBackup.snapshotId)
    assert.ok(modifiedSnap && modifiedSnap.changedCount >= 1, 'Live diff should detect modified cordis.patch.yml')

    // Repair-links HTTP endpoint MUST return HTTP 200 (never HTTP 400) even when unresolvable links remain
    const httpRepairDesktop = await invokeMockHttp('/api/dsh-guard/repair-links', 'POST', { target: 'desktop' })
    assert.equal(httpRepairDesktop.statusCode, 200)
    assert.equal(httpRepairDesktop.json.ok, true)
    assert.equal(httpRepairDesktop.json.allRepaired, false)
    assert.equal(httpRepairDesktop.json.unresolvableCount, 1)
    assert.ok(Array.isArray(httpRepairDesktop.json.unresolvedNames) && httpRepairDesktop.json.unresolvedNames.includes('orphan-unresolvable'))
    assert.ok(String(httpRepairDesktop.json.message || '').length > 0)

    const httpPin = await invokeMockHttp('/api/dsh-guard/snapshots/pin', 'POST', { snapshotId: toolBackup.snapshotId, pinned: true, pinLabel: 'HTTP置顶' })
    assert.equal(httpPin.statusCode, 200)
    assert.equal(httpPin.json.pinned, true)

    const httpProbe = await invokeMockHttp('/api/dsh-guard/mcp/probe', 'POST', { target: 'web' })
    assert.equal(httpProbe.statusCode, 200)
    assert.equal(httpProbe.json.total, 5)

    const httpTimeout = await invokeMockHttp('/api/dsh-guard/mcp/timeout', 'POST', { target: 'web', id: 'mcp-github', timeoutMs: 75000 })
    assert.equal(httpTimeout.statusCode, 200)
    assert.equal(httpTimeout.json.toolCallTimeoutMs, 75000)

    const httpSkillToggle = await invokeMockHttp('/api/dsh-guard/skills/toggle', 'POST', {
      skillId: mySkill.id,
      modelVisible: false,
    })
    assert.equal(httpSkillToggle.statusCode, 200)
    assert.equal(httpSkillToggle.json.skill.modelVisible, false)
    await invokeMockHttp('/api/dsh-guard/skills/toggle', 'POST', { skillId: mySkill.id, modelVisible: true })

    const httpRestore = await invokeMockHttp('/api/dsh-guard/snapshots/restore-config', 'POST', { snapshotId: toolBackup.snapshotId })
    assert.equal(httpRestore.statusCode, 200)
    assert.equal(httpRestore.json.ok, true)
    assert.ok(httpRestore.json.restoredFiles.includes('profiles/web/cordis.patch.yml'))
    assert.equal(readFileSync(join(webDir, 'cordis.patch.yml'), 'utf8').includes(customMarker), false)

    // HTTP blind write via POST route must not echo secret
    const httpCred = await invokeMockHttp('/api/dsh-guard/credential-key', 'POST', { key: 'CUSTOM_TOKEN_TEST', value: 'sec-http-never-echo-7766' })
    assert.equal(httpCred.statusCode, 200)
    assert.equal(httpCred.body.includes('sec-http-never-echo-7766'), false)

    const httpOpenGet = await invokeMockHttp('/api/dsh-guard/open', 'GET')
    assert.equal(httpOpenGet.statusCode, 405)

    // Verify all 11 new Phase 2 HTTP routes work & reject unauthenticated callers
    const httpScenes = await invokeMockHttp('/api/dsh-guard/scenes?target=web', 'GET')
    assert.equal(httpScenes.statusCode, 200)
    assert.equal(httpScenes.json.builtinCount, 3)

    const httpSceneSave = await invokeMockHttp('/api/dsh-guard/scenes/save', 'POST', { id: 'http-custom', name: 'HTTP Custom', target: 'web' })
    assert.equal(httpSceneSave.statusCode, 200)
    const httpScenePrev = await invokeMockHttp('/api/dsh-guard/scenes/preview', 'POST', { sceneId: 'lean-coding', target: 'web' })
    assert.equal(httpScenePrev.statusCode, 200)
    const httpSceneApply = await invokeMockHttp('/api/dsh-guard/scenes/apply', 'POST', { sceneId: 'creative-full', target: 'web', dryRun: true })
    assert.equal(httpSceneApply.statusCode, 200)
    assert.equal(httpSceneApply.json.dryRun, true)
    const httpSceneDel = await invokeMockHttp('/api/dsh-guard/scenes/delete', 'POST', { sceneId: 'http-custom' })
    assert.equal(httpSceneDel.statusCode, 200)

    const httpDiff = await invokeMockHttp('/api/dsh-guard/profile-diff?source=web&target=desktop', 'GET')
    assert.equal(httpDiff.statusCode, 200)
    const httpSyncDry = await invokeMockHttp('/api/dsh-guard/profile-sync', 'POST', { source: 'web', target: 'desktop', dryRun: true })
    assert.equal(httpSyncDry.statusCode, 200)

    const httpStorage = await invokeMockHttp('/api/dsh-guard/storage', 'GET')
    assert.equal(httpStorage.statusCode, 200)
    const httpRecycle = await invokeMockHttp('/api/dsh-guard/storage/recycle', 'POST', { buckets: ['cache', 'profile-bak'], dryRun: false })
    assert.equal(httpRecycle.statusCode, 200)
    assert.equal(httpRecycle.json.movedCount, 2)
    const httpRestoreRecycle = await invokeMockHttp('/api/dsh-guard/storage/restore', 'POST', { batchId: httpRecycle.json.batchId })
    assert.equal(httpRestoreRecycle.statusCode, 200)
    assert.equal(httpRestoreRecycle.json.restoredCount, 2)

    const httpRadar = await invokeMockHttp('/api/dsh-guard/logs/radar?hours=48', 'GET')
    assert.equal(httpRadar.statusCode, 200)
    assert.equal(httpRadar.json.errorCount, 2)

    // Verify all 7 new Phase 3 HTTP routes
    const httpRouting = await invokeMockHttp('/api/dsh-guard/routing?target=web', 'GET')
    assert.equal(httpRouting.statusCode, 200)
    assert.equal(httpRouting.json.summary.providerCount, 1)
    const httpModelToggleDry = await invokeMockHttp('/api/dsh-guard/routing/model-toggle', 'POST', {
      target: 'web',
      providerId: 'deepseek',
      modelId: 'deepseek-chat',
      disabled: true,
    })
    assert.equal(httpModelToggleDry.statusCode, 400, 'Disabling the sole model must fail cleanly with 400')
    const httpTuneDry = await invokeMockHttp('/api/dsh-guard/routing/tune', 'POST', {
      target: 'web',
      providerId: 'deepseek',
      reasoning: 'medium',
      cacheRetention: 'short',
      dryRun: true,
    })
    assert.equal(httpTuneDry.statusCode, 200)
    assert.equal(httpTuneDry.json.dryRun, true)

    const httpBaseline = await invokeMockHttp('/api/dsh-guard/baseline?target=web', 'GET')
    assert.equal(httpBaseline.statusCode, 200)
    assert.ok(httpBaseline.json.posture)

    const httpBpExport = await invokeMockHttp('/api/dsh-guard/blueprint/export?target=web', 'GET')
    assert.equal(httpBpExport.statusCode, 200)
    assert.equal(httpBpExport.json.blueprint.sanitized, true)

    const httpBpPrev = await invokeMockHttp('/api/dsh-guard/blueprint/preview', 'POST', {
      target: 'desktop',
      blueprint: httpBpExport.json.blueprint,
    })
    assert.equal(httpBpPrev.statusCode, 200)

    const httpBpImpDry = await invokeMockHttp('/api/dsh-guard/blueprint/import', 'POST', {
      target: 'desktop',
      blueprint: httpBpExport.json.blueprint,
      dryRun: true,
    })
    assert.equal(httpBpImpDry.statusCode, 200)
    assert.equal(httpBpImpDry.json.dryRun, true)

    // Verify all 8 new Phase 4 HTTP routes
    const httpContractSummary = await invokeMockHttp('/api/dsh-guard/contract/summary?target=web&refresh=1', 'GET')
    assert.equal(httpContractSummary.statusCode, 200)
    assert.equal(httpContractSummary.json.summary.kind, 'dsh-guard-health-summary')

    const httpPlanCreate = await invokeMockHttp('/api/dsh-guard/contract/plans/create', 'POST', {
      operation: 'repair-links',
      target: 'web',
      reason: 'http plan smoke',
    })
    assert.equal(httpPlanCreate.statusCode, 200)
    assert.equal(httpPlanCreate.json.plan.status, 'pending')

    const httpPlansList = await invokeMockHttp('/api/dsh-guard/contract/plans', 'GET')
    assert.equal(httpPlansList.statusCode, 200)
    assert.ok(httpPlansList.json.plans.some((p) => p.planId === httpPlanCreate.json.plan.planId))

    const httpPlanCancel = await invokeMockHttp('/api/dsh-guard/contract/plans/cancel', 'POST', {
      planId: httpPlanCreate.json.plan.planId,
    })
    assert.equal(httpPlanCancel.statusCode, 200)
    assert.equal(httpPlanCancel.json.plan.status, 'cancelled')

    const httpPlanCreateExec = await invokeMockHttp('/api/dsh-guard/contract/plans/create', 'POST', {
      operation: 'storage-recycle',
      target: 'web',
      params: { buckets: ['cache'] },
      reason: 'http approve smoke',
    })
    assert.equal(httpPlanCreateExec.statusCode, 200)
    const httpPlanApprove = await invokeMockHttp('/api/dsh-guard/contract/plans/approve', 'POST', {
      planId: httpPlanCreateExec.json.plan.planId,
    })
    assert.equal(httpPlanApprove.statusCode, 200)
    assert.equal(httpPlanApprove.json.plan.status, 'executed')

    const httpTicketCreate = await invokeMockHttp('/api/dsh-guard/contract/tickets/create', 'POST', {
      category: 'host-restart',
      priority: 'normal',
      target: 'web',
      title: 'HTTP smoke restart ticket',
    })
    assert.equal(httpTicketCreate.statusCode, 200)
    const httpTicketsList = await invokeMockHttp('/api/dsh-guard/contract/tickets?target=web', 'GET')
    assert.equal(httpTicketsList.statusCode, 200)
    assert.ok(Array.isArray(httpTicketsList.json.suggestions))
    const httpTicketUpdate = await invokeMockHttp('/api/dsh-guard/contract/tickets/update', 'POST', {
      ticketId: httpTicketCreate.json.ticket.ticketId,
      status: 'resolved',
      resolutionNote: 'http verified',
    })
    assert.equal(httpTicketUpdate.statusCode, 200)
    assert.equal(httpTicketUpdate.json.ticket.status, 'resolved')

    mockRejection = 401
    for (const [protectedPath, method] of [
      ['/api/dsh-guard/overview', 'GET'],
      ['/api/dsh-guard/toggle-entry', 'POST'],
      ['/api/dsh-guard/credential-key', 'POST'],
      ['/api/dsh-guard/snapshots/restore-config', 'POST'],
      ['/api/dsh-guard/snapshots/pin', 'POST'],
      ['/api/dsh-guard/mcp/probe', 'POST'],
      ['/api/dsh-guard/mcp/timeout', 'POST'],
      ['/api/dsh-guard/skills/toggle', 'POST'],
      ['/api/dsh-guard/scenes', 'GET'],
      ['/api/dsh-guard/scenes/preview', 'POST'],
      ['/api/dsh-guard/scenes/apply', 'POST'],
      ['/api/dsh-guard/scenes/save', 'POST'],
      ['/api/dsh-guard/scenes/delete', 'POST'],
      ['/api/dsh-guard/profile-diff', 'GET'],
      ['/api/dsh-guard/profile-sync', 'POST'],
      ['/api/dsh-guard/storage', 'GET'],
      ['/api/dsh-guard/storage/recycle', 'POST'],
      ['/api/dsh-guard/storage/restore', 'POST'],
      ['/api/dsh-guard/logs/radar', 'GET'],
      ['/api/dsh-guard/routing', 'GET'],
      ['/api/dsh-guard/routing/model-toggle', 'POST'],
      ['/api/dsh-guard/routing/tune', 'POST'],
      ['/api/dsh-guard/baseline', 'GET'],
      ['/api/dsh-guard/blueprint/export', 'GET'],
      ['/api/dsh-guard/blueprint/preview', 'POST'],
      ['/api/dsh-guard/blueprint/import', 'POST'],
      ['/api/dsh-guard/contract/summary', 'GET'],
      ['/api/dsh-guard/contract/plans', 'GET'],
      ['/api/dsh-guard/contract/plans/create', 'POST'],
      ['/api/dsh-guard/contract/plans/approve', 'POST'],
      ['/api/dsh-guard/contract/plans/cancel', 'POST'],
      ['/api/dsh-guard/contract/tickets', 'GET'],
      ['/api/dsh-guard/contract/tickets/create', 'POST'],
      ['/api/dsh-guard/contract/tickets/update', 'POST'],
    ]) {
      const denied = await invokeMockHttp(protectedPath, method, method === 'POST' ? {} : undefined)
      assert.equal(denied.statusCode, 401, `${protectedPath} must enforce 401 auth gate`)
    }
    mockRejection = 0
  } finally {
    if (prevDshHome === undefined) delete process.env.DSH_HOME
    else process.env.DSH_HOME = prevDshHome
    if (prevGuardHome === undefined) delete process.env.DSHGUARD_HOME
    else process.env.DSHGUARD_HOME = prevGuardHome
    if (prevAppData === undefined) delete process.env.APPDATA
    else process.env.APPDATA = prevAppData
    if (prevXdgConfig === undefined) delete process.env.XDG_CONFIG_HOME
    else process.env.XDG_CONFIG_HOME = prevXdgConfig
  }

  // 4. Verify Web UI client entry registration via ModuleLoader stub (no React.Fragment!)
  let loadedModule = null
  const hadWindow = Object.prototype.hasOwnProperty.call(globalThis, 'window')
  const prevWindow = globalThis.window
  globalThis.window = {
    __ModuleLoader__: {
      load(entry) { loadedModule = entry },
    },
  }
  try {
    await import('../lib/client.js')
    assert.ok(loadedModule, 'lib/client.js should register via __ModuleLoader__.load')
    assert.equal(loadedModule.id, '@gluztm/dsh-guard')
    const clientPlugin = loadedModule.factory(() => ({
      createElement: (...args) => args,
      useState: (init) => [init, () => {}],
      useEffect: () => {},
      Component: class {},
    }))
    assert.deepEqual(clientPlugin.inject, ['slots', 'sidebarRightTabs'])
    const clientTabs = []
    const clientSlots = []
    clientPlugin.apply({
      effect: (fn) => { const d = fn(); return typeof d === 'function' ? d : () => {} },
      get: (svc) => (svc === 'sidebarRightTabs' ? { register: (t) => { clientTabs.push(t); return () => {} } } : null),
      slots: {
        inject: (_name, cb) => cb(),
        register: (meta) => { clientSlots.push(meta); return () => {} },
      },
    })
    assert.deepEqual(clientTabs.map((t) => t.id), ['dsh-guard'])
    assert.deepEqual(clientSlots.map((s) => s.name).sort(), ['main', 'sidebar.panellist', 'sidebar.right.pane.tab'])
  } finally {
    if (hadWindow) globalThis.window = prevWindow
    else delete globalThis.window
  }

  const clientSrc = readFileSync(join(pkgRoot, 'lib', 'client.js'), 'utf8')
  assert.equal(clientSrc.includes('React.Fragment'), false, 'Client UI must NEVER use React.Fragment')
  assert.equal(clientSrc.includes('dshg-hero'), false, 'Client UI should use the unified KPI header instead of legacy dshg-hero banner')
  assert.ok(clientSrc.includes('dshg-boundary'), 'Client UI should render collapsible desktop boundary disclosures')

  // 5. Verify CLI execution in subprocess (status, status --target desktop, context, mcp-probe, audit, backup desktop)
  const cliOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'status', '--dsh-home', dshHome, '--guard-home', guardHome, '--json'],
    { encoding: 'utf8' },
  )
  const cliJson = JSON.parse(cliOut)
  assert.equal(cliJson.companionVersion, '2.7.0')
  assert.equal(cliOut.includes(secretToken), false, 'Secret leaked via CLI!')

  const cliDesktopOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'status', '--target', 'desktop', '--dsh-home', dshHome, '--guard-home', guardHome, '--json'],
    { encoding: 'utf8' },
  )
  const cliDesktopJson = JSON.parse(cliDesktopOut)
  assert.equal(cliDesktopJson.activeProfile, 'desktop')
  assert.deepEqual(cliDesktopJson.profileNames, ['desktop'])
  assert.equal(cliDesktopOut.includes('headless'), false)
  assert.equal(cliDesktopOut.includes('custom-profile'), false)

  const cliCtxOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'context', '--dsh-home', dshHome, '--guard-home', guardHome, '--json'],
    { encoding: 'utf8' },
  )
  assert.ok(Array.isArray(JSON.parse(cliCtxOut).profiles))

  const cliProbeOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'mcp-probe', '--target', 'web', '--dsh-home', dshHome, '--guard-home', guardHome, '--json'],
    { encoding: 'utf8' },
  )
  assert.equal(JSON.parse(cliProbeOut).total, 5)

  const cliAuditOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'audit', '--dsh-home', dshHome, '--json'],
    { encoding: 'utf8' },
  )
  assert.ok(JSON.parse(cliAuditOut).total >= 1)

  const cliBackupOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'backup', 'desktop', '--dsh-home', dshHome, '--json'],
    { encoding: 'utf8' },
  )
  const cliBackupJson = JSON.parse(cliBackupOut)
  assert.equal(cliBackupJson.ok, true)
  assert.equal(cliBackupJson.snapshot.target, 'desktop')

  const cliScenesJson = JSON.parse(
    execFileSync(
      process.execPath,
      [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'scenes', '--target', 'web', '--dsh-home', dshHome, '--json'],
      { encoding: 'utf8' },
    ),
  )
  assert.equal(cliScenesJson.ok, true)
  assert.equal(cliScenesJson.builtinCount, 3)

  const cliDiffJson = JSON.parse(
    execFileSync(
      process.execPath,
      [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'diff', 'web', 'desktop', '--dsh-home', dshHome, '--json'],
      { encoding: 'utf8' },
    ),
  )
  assert.equal(cliDiffJson.ok, true)

  const cliStorageJson = JSON.parse(
    execFileSync(
      process.execPath,
      [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'storage', '--dsh-home', dshHome, '--json'],
      { encoding: 'utf8' },
    ),
  )
  assert.equal(cliStorageJson.ok, true)
  assert.ok(cliStorageJson.skippedSensitiveCount >= 2)

  const cliLogsOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'logs', '--hours', '24', '--dsh-home', dshHome, '--json'],
    { encoding: 'utf8', env: { ...process.env, APPDATA: sandbox, XDG_CONFIG_HOME: sandbox } },
  )
  const cliLogsJson = JSON.parse(cliLogsOut)
  assert.equal(cliLogsJson.ok, true)
  assert.equal(cliLogsOut.includes('sk-test-secret-abcdef1234'), false)

  const cliRoutingJson = JSON.parse(
    execFileSync(
      process.execPath,
      [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'routing', '--target', 'web', '--dsh-home', dshHome, '--json'],
      { encoding: 'utf8' },
    ),
  )
  assert.equal(cliRoutingJson.ok, true)
  assert.equal(cliRoutingJson.summary.providerCount, 1)

  const cliBaselineJson = JSON.parse(
    execFileSync(
      process.execPath,
      [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'baseline', '--target', 'web', '--dsh-home', dshHome, '--json'],
      { encoding: 'utf8' },
    ),
  )
  assert.equal(cliBaselineJson.ok, true)
  assert.ok(cliBaselineJson.posture)

  const bpFile = join(sandbox, 'cli-blueprint.json')
  const cliBpOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'blueprint', 'export', '--target', 'web', '--out', bpFile, '--dsh-home', dshHome, '--json'],
    { encoding: 'utf8' },
  )
  const cliBpJson = JSON.parse(cliBpOut)
  assert.equal(cliBpJson.sanitized, true)
  assert.equal(existsSync(bpFile), true)
  const cliBpPrevJson = JSON.parse(
    execFileSync(
      process.execPath,
      [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'blueprint', 'preview', '--target', 'desktop', '--in', bpFile, '--dsh-home', dshHome, '--json'],
      { encoding: 'utf8' },
    ),
  )
  assert.equal(cliBpPrevJson.ok, true)

  const cliSummaryJson = JSON.parse(
    execFileSync(
      process.execPath,
      [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'summary', '--target', 'web', '--dsh-home', dshHome, '--json'],
      { encoding: 'utf8' },
    ),
  )
  assert.equal(cliSummaryJson.ok, true)
  assert.equal(cliSummaryJson.summary.kind, 'dsh-guard-health-summary')

  const cliPlansJson = JSON.parse(
    execFileSync(
      process.execPath,
      [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'plans', '--dsh-home', dshHome, '--json'],
      { encoding: 'utf8' },
    ),
  )
  assert.equal(cliPlansJson.ok, true)

  const cliTicketsJson = JSON.parse(
    execFileSync(
      process.execPath,
      [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'tickets', '--dsh-home', dshHome, '--json'],
      { encoding: 'utf8' },
    ),
  )
  assert.equal(cliTicketsJson.ok, true)

  console.log('dsh-guard v2.7.0 smoke test PASSED (single-track + routing + baseline + blueprint + Phase 4 governance contract + 37 HTTP routes + 16 tools + CLI checks)')
} finally {
  if (probeServer) {
    await new Promise((r) => probeServer.close(() => r()))
  }
  rmSync(sandbox, { recursive: true, force: true })
}
