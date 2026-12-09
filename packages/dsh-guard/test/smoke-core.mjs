import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import {
  detectActiveProfile,
  discoverProfiles,
  formatHealthText,
  formatMcpProbeText,
  inspectHealth,
  inspectSkills,
  openGuard,
  probeMcpServers,
  toggleSkillVisibility,
  updateMcpTimeout,
} from '../lib/index.mjs'

export async function runCoreSmoke(fx) {
  const { sandbox, dshHome, agentsHome, webDir, guardHome, secretToken, oauthSecret, userSkillPath } = fx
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
  assert.ok(String(report.guard.installerUrl || '').endsWith('/DSHGuard-Setup-2.5.0.exe'))

  // 1b. Missing DSHGuard.exe keeps status summary concise
  const missingGuardReport = inspectHealth({ dshHome, guardHome: join(sandbox, 'nonexistent-guard'), agentsHome, activeProfile: 'web' })
  assert.equal(missingGuardReport.guard.installed, false)
  const missingGuardText = formatHealthText(missingGuardReport)
  assert.equal(missingGuardText.includes('DSHGuard-Setup-'), false)
  assert.equal(missingGuardText.includes(secretToken), false)
  const missingOpen = openGuard({ guardHome: join(sandbox, 'nonexistent-guard'), launch: false })
  assert.equal(missingOpen.installed, false)
  assert.ok(String(missingOpen.installerUrl || '').endsWith('/DSHGuard-Setup-2.5.0.exe'))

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

  fx.mySkill = mySkill
}
