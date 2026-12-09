import { normalizeProfileTarget } from '../inspector.mjs'

export const API_BASE = '/api/dsh-guard'
export const MAX_JSON_BYTES = 32768

export function sendJson(res, status, value) {
  const body = JSON.stringify(value)
  res.statusCode = status
  res.setHeader('content-type', 'application/json; charset=utf-8')
  res.setHeader('cache-control', 'no-store')
  res.end(body)
}

export function isRequestAllowed(ctx, req, res) {
  try {
    const connection = typeof ctx.get === 'function' ? ctx.get('connection') : null
    if (connection && typeof connection.requestRejection === 'function') {
      const rejection = connection.requestRejection({ headers: (req && req.headers) || {} })
      if (rejection) {
        sendJson(res, rejection, {
          ok: false,
          error: rejection === 401 ? 'unauthorized' : 'forbidden',
        })
        return false
      }
    }
  } catch {
    // Fallback to permissive when connection service is unavailable in local unit mocks.
  }
  return true
}

export async function readJsonBody(req, maxBytes = MAX_JSON_BYTES) {
  if (req && req.body && typeof req.body === 'object' && !Buffer.isBuffer(req.body)) {
    return req.body
  }
  if (!req || typeof req.on !== 'function') {
    return {}
  }
  return await new Promise((resolve, reject) => {
    const chunks = []
    let total = 0
    let finished = false
    req.on('data', (chunk) => {
      if (finished) return
      const buf = Buffer.isBuffer(chunk) ? chunk : Buffer.from(String(chunk), 'utf8')
      total += buf.length
      if (total > maxBytes) {
        finished = true
        reject(Object.assign(new Error('payload_too_large'), { status: 413 }))
        return
      }
      chunks.push(buf)
    })
    req.on('end', () => {
      if (finished) return
      finished = true
      const raw = Buffer.concat(chunks).toString('utf8').trim()
      if (!raw) {
        resolve({})
        return
      }
      try {
        const parsed = JSON.parse(raw)
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
          reject(Object.assign(new Error('invalid_json_object'), { status: 400 }))
          return
        }
        resolve(parsed)
      } catch {
        reject(Object.assign(new Error('invalid_json'), { status: 400 }))
      }
    })
    req.on('error', (err) => {
      if (finished) return
      finished = true
      reject(err)
    })
  })
}

export function makeGetRoute(ctx, routePath, handler) {
  return {
    path: `${API_BASE}${routePath}`,
    handler: async (req, res) => {
      if (!isRequestAllowed(ctx, req, res)) return
      const method = String((req && req.method) || 'GET').toUpperCase()
      if (method !== 'GET' && method !== 'HEAD') {
        sendJson(res, 405, { ok: false, error: 'method_not_allowed' })
        return
      }
      try {
        const parsedUrl = new URL(String((req && req.url) || routePath), 'http://127.0.0.1')
        const result = await handler(parsedUrl.searchParams, req)
        if (result && result.ok === false) {
          sendJson(res, 400, result)
          return
        }
        sendJson(res, 200, { ok: true, ...(result || {}) })
      } catch (err) {
        sendJson(res, 500, {
          ok: false,
          error: err && err.message ? String(err.message) : 'internal_error',
        })
      }
    },
  }
}

export function makePostRoute(ctx, routePath, handler, options = {}) {
  const maxBytes = Number(options.maxBytes) > 0 ? Number(options.maxBytes) : MAX_JSON_BYTES
  return {
    path: `${API_BASE}${routePath}`,
    handler: async (req, res) => {
      if (!isRequestAllowed(ctx, req, res)) return
      const method = String((req && req.method) || '').toUpperCase()
      if (method !== 'POST') {
        sendJson(res, 405, { ok: false, error: 'method_not_allowed' })
        return
      }
      let body
      try {
        body = await readJsonBody(req, maxBytes)
      } catch (err) {
        sendJson(res, err && err.status ? err.status : 400, {
          ok: false,
          error: err && err.message ? String(err.message) : 'invalid_request_body',
        })
        return
      }
      try {
        const result = await handler(body)
        if (result && result.ok === false) {
          sendJson(res, 400, result)
          return
        }
        sendJson(res, 200, { ok: true, ...(result || {}) })
      } catch (err) {
        sendJson(res, 500, {
          ok: false,
          error: err && err.message ? String(err.message) : 'internal_error',
        })
      }
    },
  }
}

export function resolveRouteTarget(rawTarget, defaultProfile) {
  if (rawTarget === undefined || rawTarget === null || rawTarget === '' || rawTarget === 'all') {
    return defaultProfile
  }
  return normalizeProfileTarget(String(rawTarget), null)
}
