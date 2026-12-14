import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { existsSync, readFileSync } from 'node:fs'
import { join } from 'node:path'

export async function runCliSmoke(fx) {
  const { pkgRoot, sandbox, dshHome, guardHome, secretToken } = fx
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
      useCallback: (fn) => fn,
      Component: class {},
    }))
    assert.deepEqual(clientPlugin.inject, ['slots', 'sidebarRightTabs'])
    const clientTabs = []
    const clientSlots = []
    const clientProvided = new Map()
    clientPlugin.apply({
      provide: (k, v) => { clientProvided.set(k, v) },
      effect: (fn) => { const d = fn(); return typeof d === 'function' ? d : () => {} },
      get: (svc) => (svc === 'sidebarRightTabs' ? { register: (t) => { clientTabs.push(t); return () => {} } } : null),
      slots: {
        inject: (_name, cb) => cb(),
        register: (meta) => { clientSlots.push(meta); return () => {} },
      },
    })
    assert.deepEqual(clientTabs.map((t) => t.id), ['dsh-guard'])
    assert.deepEqual(clientSlots.map((s) => s.name).sort(), ['chief.settings.extensions', 'main', 'sidebar.panellist', 'sidebar.right.pane.tab'])
    assert.equal(clientProvided.get('dshGuardUi')?.apiVersion, 'dsh-guard.ui/v1')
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
  assert.equal(cliJson.companionVersion, '2.9.0')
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

  const cliUsageOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'usage', '--range', '30d', '--dsh-home', dshHome, '--json'],
    { encoding: 'utf8' },
  )
  const cliUsageJson = JSON.parse(cliUsageOut)
  assert.equal(cliUsageJson.ok, true)
  assert.equal(cliUsageJson.overview.sessions, 2)
  assert.equal(cliUsageOut.includes(sandbox), false, 'CLI usage output MUST NEVER expose sandbox path')

  const cliReqOut = execFileSync(
    process.execPath,
    [join(pkgRoot, 'bin', 'dsh-guard.mjs'), 'usage', '--requests', '--dsh-home', dshHome, '--json'],
    { encoding: 'utf8' },
  )
  assert.equal(JSON.parse(cliReqOut).ok, true)

}
