import { mkdirSync, mkdtempSync, rmSync, symlinkSync, writeFileSync } from 'node:fs'
import net from 'node:net'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const __dirname = dirname(fileURLToPath(import.meta.url))
export const pkgRoot = resolve(__dirname, '../..')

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

export async function createSmokeFixture() {
  const sandbox = mkdtempSync(join(tmpdir(), 'dsh-guard-smoke-'))
  let probeServer = null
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

  // Sample local session_projcache numeric fixtures (zero prompts/secrets) for Usage analytics tests
  const projSessionsDir = join(dshHome, 'storages', 'session_projcache', 'sessions')
  mkdirSync(projSessionsDir, { recursive: true })
  const nowTs = Date.now()
  writeFileSync(
    join(projSessionsDir, 'session-alpha.json'),
    JSON.stringify({
      record: {
        rows: {
          workingDirectory: { val: join(sandbox, 'AlphaApp') },
          subagent: { val: {} },
          identity: { val: { createdAt: nowTs - 7200_000 } },
          sessionListMetadata: { val: { lastPromptAt: nowTs - 1800_000 } },
          modelSelection: { val: { lastUsed: { provider: 'deepseek', model: 'deepseek-chat', reasoningEffort: 'high' } } },
          sessionStats: { val: { turns: 3, steps: 10, ttftMs: 12000, ttftSteps: 6, decodeMs: 10000, decodeTokens: 2000 } },
          tokenUsage: { val: { totals: { uncachedInputTokens: 100000, outputTokens: 20000, cacheReadTokens: 880000, cacheWriteTokens: 0 } } },
          costUsage: {
            val: {
              totals: { input: 100000, output: 20000, cacheRead: 880000, cacheWrite: 0, cost: 0 },
              byProviderModel: {
                'deepseek:deepseek-chat': { input: 100000, output: 20000, cacheRead: 880000, cacheWrite: 0, cost: 0 },
              },
              recent: [
                { fp: JSON.stringify(['deepseek', 'deepseek-chat', 12000, 1200, 96000, 0, 0]), at: nowTs - 1800_000 },
              ],
            },
          },
        },
      },
    }),
  )
  writeFileSync(
    join(projSessionsDir, 'sub-beta.json'),
    JSON.stringify({
      record: {
        rows: {
          workingDirectory: { val: join(sandbox, 'BetaApp') },
          subagent: { val: { identity: { mode: 'continuable', label: 'worker', seq: 0 } } },
          identity: { val: { createdAt: nowTs - 3600_000 } },
          sessionListMetadata: { val: { lastPromptAt: nowTs - 600_000 } },
          modelSelection: { val: { lastUsed: { provider: 'anthropic', model: 'claude-sonnet-4', reasoningEffort: 'medium' } } },
          sessionStats: { val: { turns: 1, steps: 5, ttftMs: 10000, ttftSteps: 5, decodeMs: 5000, decodeTokens: 500 } },
          tokenUsage: { val: { totals: { uncachedInputTokens: 50000, outputTokens: 10000, cacheReadTokens: 200000, cacheWriteTokens: 0 } } },
          costUsage: {
            val: {
              totals: { input: 50000, output: 10000, cacheRead: 200000, cacheWrite: 0, cost: 1.25 },
              byProviderModel: {
                'anthropic:claude-sonnet-4': { input: 50000, output: 10000, cacheRead: 200000, cacheWrite: 0, cost: 1.25 },
              },
              recent: [
                { fp: JSON.stringify(['anthropic', 'claude-sonnet-4', 10000, 2000, 50000, 0, 0]), at: nowTs - 600_000 },
              ],
            },
          },
        },
      },
    }),
  )

  async function cleanup() {
    if (probeServer) {
      await new Promise((r) => probeServer.close(() => r()))
      probeServer = null
    }
    rmSync(sandbox, { recursive: true, force: true })
  }

  return {
    pkgRoot,
    sandbox,
    dshHome,
    agentsHome,
    webDir,
    desktopDir,
    headlessDir,
    customDir,
    guardHome,
    snapshotsDir,
    livePort,
    deadPort,
    secretToken,
    oauthSecret,
    userSkillPath,
    projSessionsDir,
    cleanup,
  }
}
