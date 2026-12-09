import { API_BASE } from '../constants.js'
import { translateErrorMessage } from '../i18n/index.js'
import { buildHttpErrorMessage, curCopy, patch, readJsonResponse, store } from './store.js'

export async function fetchOverview(force = false) {
  if (store.loading && !force) return
  patch({ loading: true, error: '' })
  try {
    const res = await fetch(`${API_BASE}/overview`, { credentials: 'same-origin' })
    const parsed = await readJsonResponse(res)
    const json = parsed.json
    if (!res.ok || !json || !json.ok) {
      throw new Error(buildHttpErrorMessage(res, parsed))
    }
    patch({
      loading: false,
      data: json,
      checkedAt: json.checkedAt || Date.now(),
    })
  } catch (err) {
    const rawErr = err && err.message ? String(err.message) : 'Failed to load companion state'
    patch({
      loading: false,
      error: translateErrorMessage(rawErr, store.lang),
    })
  }
}

export async function postAction(endpoint, payload, busyId, successMsgBuilder, feedbackScope = '') {
  const nextFb = { ...(store.cardFeedback || {}) }
  if (feedbackScope) delete nextFb[feedbackScope]
  patch({ busyKey: busyId, error: '', notice: '', cardFeedback: nextFb })
  try {
    const res = await fetch(`${API_BASE}${endpoint}`, {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify(payload || {}),
    })
    const parsed = await readJsonResponse(res)
    const json = parsed.json
    if (!res.ok || !json || json.ok === false) {
      throw new Error(buildHttpErrorMessage(res, parsed))
    }
    const msg = typeof successMsgBuilder === 'function' ? successMsgBuilder(json, curCopy()) : ''
    const updatedFb = { ...(store.cardFeedback || {}) }
    if (feedbackScope && msg) updatedFb[feedbackScope] = { tone: 'ok', text: msg }
    patch({ busyKey: '', notice: msg || '', cardFeedback: updatedFb })
    await fetchOverview(true)
    return json
  } catch (err) {
    const rawErr = err && err.message ? String(err.message) : 'Action failed'
    const friendly = translateErrorMessage(rawErr, store.lang)
    const updatedFb = { ...(store.cardFeedback || {}) }
    if (feedbackScope) updatedFb[feedbackScope] = { tone: 'err', text: friendly }
    patch({
      busyKey: '',
      error: friendly,
      cardFeedback: updatedFb,
    })
    return null
  }
}

export async function launchGuardDesktop() {
  await postAction('/open', {}, 'open-desktop', (json) => json.message || '')
}

export async function probeMcpsForProfile(targetProfile) {
  patch({ busyKey: 'probe-mcp', error: '', notice: '' })
  try {
    const res = await fetch(`${API_BASE}/mcp/probe`, {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify(targetProfile ? { target: targetProfile } : {}),
    })
    const parsed = await readJsonResponse(res)
    const json = parsed.json
    if (!res.ok || !json || json.ok === false) {
      throw new Error(buildHttpErrorMessage(res, parsed))
    }
    const nextMap = { ...store.mcpProbes }
    for (const r of json.results || []) {
      nextMap[`${r.profile}:${r.id}`] = r
    }
    patch({
      busyKey: '',
      mcpProbes: nextMap,
      notice: curCopy().mcpProbeDone(json.activeCount || 0, json.unhealthyCount || 0),
    })
  } catch (err) {
    patch({
      busyKey: '',
      error: translateErrorMessage(err && err.message ? String(err.message) : 'MCP probe failed', store.lang),
    })
  }
}

export async function getJson(endpoint) {
  const res = await fetch(`${API_BASE}${endpoint}`, { credentials: 'same-origin' })
  const parsed = await readJsonResponse(res)
  const json = parsed.json
  if (!res.ok || !json || json.ok === false) {
    throw new Error(buildHttpErrorMessage(res, parsed))
  }
  return json
}

export async function postJsonRaw(endpoint, payload) {
  const res = await fetch(`${API_BASE}${endpoint}`, {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify(payload || {}),
  })
  const parsed = await readJsonResponse(res)
  const json = parsed.json
  if (!res.ok || !json || json.ok === false) {
    throw new Error(buildHttpErrorMessage(res, parsed))
  }
  return json
}
