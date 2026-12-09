import assert from 'node:assert/strict'
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import {
  applyBlueprintImport,
  exportSanitizedBlueprint,
  formatBaselineText,
  formatBlueprintPlanText,
  formatRoutingText,
  inspectHealth,
  inspectModelRouting,
  inspectSecurityBaseline,
  planBlueprintImport,
  toggleModelEntry,
  tuneProviderRouting,
  validateBlueprint,
} from '../lib/index.mjs'

export async function runRoutingBaselineSmoke(fx) {
  const { sandbox } = fx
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

}
