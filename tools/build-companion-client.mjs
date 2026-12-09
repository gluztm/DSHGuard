#!/usr/bin/env node
/**
 * Zero-dependency deterministic ES-module bundler for @gluztm/dsh-guard client UI.
 *
 * Collects modules starting from `packages/dsh-guard/src/client/entry.js`,
 * runs `node --check` per module, enforces acyclic imports and unique top-level symbols,
 * enforces host compatibility rules (LF-only, no BOM, no React.Fragment, no dshg-hero,
 * keeps dshg-boundary), and emits `packages/dsh-guard/lib/client.js` wrapped in
 * `window.__ModuleLoader__.load`.
 */
import { execFileSync } from 'node:child_process'
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const __dirname = path.dirname(fileURLToPath(import.meta.url))
const REPO_ROOT = path.resolve(__dirname, '..')
const PKG_DIR = path.join(REPO_ROOT, 'packages', 'dsh-guard')
const SRC_ROOT = path.join(PKG_DIR, 'src', 'client')
const ENTRY_FILE = path.join(SRC_ROOT, 'entry.js')
const OUT_FILE = path.join(PKG_DIR, 'lib', 'client.js')
const PKG_JSON = path.join(PKG_DIR, 'package.json')
const CHECK_ONLY = process.argv.includes('--check')

function fail(msg) {
  console.error('[build-companion-client] ERROR:', msg)
  process.exit(1)
}

if (!fs.existsSync(ENTRY_FILE)) {
  fail(`Entry file not found: ${ENTRY_FILE}`)
}

function assertCleanLfNoBom(filePath) {
  const buf = fs.readFileSync(filePath)
  if (buf.length >= 3 && buf[0] === 0xef && buf[1] === 0xbb && buf[2] === 0xbf) {
    fail(`UTF-8 BOM is forbidden in ${path.relative(REPO_ROOT, filePath)}`)
  }
  if (buf.includes(0x0d)) {
    fail(`CRLF (\\r) is forbidden in ${path.relative(REPO_ROOT, filePath)} — must be pure LF`)
  }
  return buf.toString('utf8')
}

function parseModule(filePath) {
  execFileSync(process.execPath, ['--check', filePath], { stdio: 'pipe' })
  const src = assertCleanLfNoBom(filePath)
  const relDir = path.dirname(filePath)
  const importedFromMap = []

  const importRe = /(?:^|\n)import\s*\{([\s\S]*?)\}\s*from\s*['"](\.[^'"]+)['"][ \t]*;?[ \t]*(?=\n|$)/g
  let m
  while ((m = importRe.exec(src)) !== null) {
    const names = m[1]
      .split(',')
      .map((s) => s.trim())
      .filter(Boolean)
      .map((s) => s.split(/\s+as\s+/)[0].trim())
    const target = path.resolve(relDir, m[2])
    importedFromMap.push({ target, names })
  }

  const exportsSet = new Set()
  const exportDeclRe = /(?:^|\n)export\s+(?:async\s+)?(?:function|const|let|var|class)\s+([A-Za-z0-9_$]+)/g
  while ((m = exportDeclRe.exec(src)) !== null) {
    exportsSet.add(m[1])
  }
  const exportListRe = /(?:^|\n)export\s*\{([\s\S]*?)\}[ \t]*;?[ \t]*(?=\n|$)/g
  while ((m = exportListRe.exec(src)) !== null) {
    for (const part of m[1].split(',')) {
      const clean = part.trim()
      if (!clean) continue
      const alias = clean.split(/\s+as\s+/).pop().trim()
      exportsSet.add(alias)
    }
  }

  let body = src
  body = body.replace(/(?:^|\n)import\s*\{[\s\S]*?\}\s*from\s*['"]\.[^'"]+['"][ \t]*;?[ \t]*(?=\n|$)/g, '')
  body = body.replace(/(?:^|\n)export\s*\{[\s\S]*?\}[ \t]*;?[ \t]*(?=\n|$)/g, '')
  body = body.replace(/(^|\n)export\s+(?=(?:async\s+)?(?:function|const|let|var|class)\s+)/g, '$1')
  body = body.replace(/^\n+/, '').replace(/\n+$/, '')

  return {
    filePath,
    relName: path.relative(SRC_ROOT, filePath).replace(/\\/g, '/'),
    src,
    imports: importedFromMap,
    exportsSet,
    body,
  }
}

const modules = new Map()
const topoOrder = []
const visitState = new Map()

function visit(filePath, stack = []) {
  const norm = path.resolve(filePath)
  const st = visitState.get(norm) || 0
  if (st === 1) {
    const cycle = [...stack, path.relative(SRC_ROOT, norm)].join(' -> ')
    fail(`Circular dependency in src/client: ${cycle}`)
  }
  if (st === 2) return
  if (!fs.existsSync(norm)) {
    fail(`Missing imported module: ${norm} (from ${stack[stack.length - 1] || 'root'})`)
  }
  visitState.set(norm, 1)
  const mod = parseModule(norm)
  modules.set(norm, mod)
  for (const imp of mod.imports) {
    visit(imp.target, [...stack, mod.relName])
    const targetMod = modules.get(path.resolve(imp.target))
    for (const sym of imp.names) {
      if (!targetMod.exportsSet.has(sym)) {
        fail(`Module ${mod.relName} imports missing export "${sym}" from ${targetMod.relName}`)
      }
    }
  }
  visitState.set(norm, 2)
  topoOrder.push(norm)
}

visit(ENTRY_FILE, [])

function collectSourceFiles(dir, list = []) {
  for (const ent of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, ent.name)
    if (ent.isDirectory()) collectSourceFiles(full, list)
    else if (ent.isFile() && ent.name.endsWith('.js')) list.push(path.resolve(full))
  }
  return list
}

const allSrcFiles = collectSourceFiles(SRC_ROOT)
const orphans = allSrcFiles.filter((f) => !modules.has(f)).map((f) => path.relative(SRC_ROOT, f).split(path.sep).join('/'))
if (orphans.length > 0) {
  fail(`Unreferenced orphan module(s) under src/client: ${orphans.join(', ')}`)
}

const declOwners = new Map()
for (const modPath of topoOrder) {
  const mod = modules.get(modPath)
  if (mod.relName === 'react-runtime.js') continue
  const lines = mod.body.split('\n')
  for (let i = 0; i < lines.length; i += 1) {
    const dm = lines[i].match(/^(?:async\s+)?(?:function|const|let|var|class)\s+([A-Za-z0-9_$]+)/)
    if (!dm) continue
    const sym = dm[1]
    if (declOwners.has(sym)) {
      fail(`Duplicate client top-level symbol "${sym}" in ${mod.relName} (already declared in ${declOwners.get(sym)})`)
    }
    declOwners.set(sym, mod.relName)
  }
}

// Enforce synchronized package.json version & client VERSION constant
const pkgJson = JSON.parse(fs.readFileSync(PKG_JSON, 'utf8'))
const constPath = path.join(SRC_ROOT, 'constants.js')
const clientVerMatch = fs.existsSync(constPath)
  ? fs.readFileSync(constPath, 'utf8').match(/export\s+const\s+VERSION\s*=\s*['"]([^'"]+)['"]/)
  : null
const pkgVer = String(pkgJson.version || '').trim()
const clientVer = clientVerMatch ? clientVerMatch[1].trim() : ''
if (!pkgVer || !clientVer || pkgVer !== clientVer) {
  fail(`Version mismatch: package.json "${pkgVer}" !== src/client/constants.js VERSION "${clientVer}"`)
}

const parts = []
parts.push(
  '/**',
  ' * Client half of @gluztm/dsh-guard — Cross-platform DSH profile manager,',
  ' * plugin/MCP switchboard, one-way .credentials.yaml writer, llm-pi-ai inspector,',
  ' * and local config snapshot & diff rollback panel for DeepSeek Harness.',
  ' *',
  ' * Auto-generated by `tools/build-companion-client.mjs` from `packages/dsh-guard/src/client/`.',
  ' * Do not hand-edit this generated bundle; edit source modules under `src/client/` and rebuild.',
  ' * Strictly zero-secret-leak: never reads, displays, or transmits plaintext secret values.',
  ' * Uses only React.createElement, useState, useEffect, and Component for universal ModuleLoader compatibility.',
  ' */',
  'window.__ModuleLoader__.load({',
  "  id: '@gluztm/dsh-guard',",
  '  factory(require) {',
)

const hasReactRuntime = topoOrder.some((p) => modules.get(p).relName === 'react-runtime.js')
if (hasReactRuntime) {
  parts.push("    const React = require('react')")
  parts.push('    const h = React.createElement')
  parts.push('')
}

for (const modPath of topoOrder) {
  const mod = modules.get(modPath)
  if (mod.relName === 'react-runtime.js') continue
  parts.push(`    // === [module: src/client/${mod.relName}] ===`)
  for (const line of mod.body.split('\n')) {
    parts.push(line === '' ? '' : `    ${line}`)
  }
  parts.push('')
}

parts.push('    return createClientPlugin()')
parts.push('  },')
parts.push('})')

const built = parts.join('\n').replace(/\r\n/g, '\n') + '\n'

// Host & UI safety assertions on assembled bundle
if (/React\.Fragment/.test(built)) {
  fail('Forbidden identifier React.Fragment found in built client bundle')
}
if (/dshg-hero/.test(built)) {
  fail('Forbidden class dshg-hero found in built client bundle')
}
if (!/dshg-boundary/.test(built)) {
  fail('Required class dshg-boundary missing in built client bundle')
}

if (CHECK_ONLY) {
  if (!fs.existsSync(OUT_FILE)) {
    fail(`Output file ${OUT_FILE} does not exist`)
  }
  const onDisk = assertCleanLfNoBom(OUT_FILE)
  if (onDisk !== built) {
    fail(`packages/dsh-guard/lib/client.js is out of sync with packages/dsh-guard/src/client/ (run \`node tools/build-companion-client.mjs\`)`)
  }
  console.log(`COMPANION_CLIENT_CHECK OK (modules=${topoOrder.length}, decls=${declOwners.size}, bytes=${Buffer.byteLength(built, 'utf8')})`)
} else {
  fs.writeFileSync(OUT_FILE, built, { encoding: 'utf8' })
  execFileSync(process.execPath, ['--check', OUT_FILE], { stdio: 'pipe' })
  assertCleanLfNoBom(OUT_FILE)
  console.log(`Built packages/dsh-guard/lib/client.js from ${topoOrder.length} modules (${built.split('\n').length} lines, ${Buffer.byteLength(built, 'utf8')} bytes)`)
}
