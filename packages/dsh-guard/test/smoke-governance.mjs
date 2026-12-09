import assert from 'node:assert/strict'
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import {
  applyScene,
  createSnapshot,
  deleteCustomScene,
  executeStorageCleanup,
  formatLogRadarText,
  formatProfileDiffText,
  formatScenesText,
  formatSnapshotsText,
  formatStorageHygieneText,
  inspectHealth,
  inspectLogRadar,
  inspectProfileDiff,
  inspectSkills,
  inspectSnapshots,
  inspectStorageHygiene,
  listRecycleBatches,
  listScenes,
  pinSnapshot,
  planStorageCleanup,
  previewSceneApply,
  readAuditLog,
  redactLogLine,
  repairBrokenModuleLinks,
  restoreRecycleBatch,
  saveCustomScene,
  syncProfileSections,
  togglePatchEntry,
  upsertCredentialKey,
} from '../lib/index.mjs'

export async function runGovernanceSmoke(fx) {
  const { sandbox, dshHome, agentsHome, webDir, desktopDir, guardHome, secretToken, oauthSecret } = fx
  const { mySkill } = fx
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

  fx.newKeyValue = newKeyValue
}
