import { COPY, translateErrorMessage } from '../i18n/index.js'
import { getJson, postJsonRaw } from './api-core.js'
import { patch, store } from './store.js'

export async function fetchUsageRequests(opts = {}) {
  const nextPage = opts.page !== undefined ? opts.page : store.usageReqPage
  const nextStatus = opts.status !== undefined ? opts.status : store.usageReqStatus
  const nextProv = opts.provider !== undefined ? opts.provider : store.usageReqProvider
  const nextSearch = opts.search !== undefined ? opts.search : store.usageReqSearch
  patch({
    usageReqPage: nextPage,
    usageReqStatus: nextStatus,
    usageReqProvider: nextProv,
    usageReqSearch: nextSearch,
  })
  try {
    const params = new URLSearchParams()
    params.set('range', opts.range !== undefined ? opts.range : store.usageRange || 'all')
    const proj = opts.project !== undefined ? opts.project : store.usageProject
    if (proj) params.set('project', proj)
    if (nextStatus && nextStatus !== 'all') params.set('status', nextStatus)
    if (nextProv) params.set('provider', nextProv)
    if (nextSearch) params.set('q', nextSearch)
    params.set('page', String(nextPage || 1))
    params.set('pageSize', '25')
    if (opts.forceRefresh) params.set('refresh', '1')
    const json = await getJson(`/usage/requests?${params.toString()}`)
    patch({ usageReqData: json, usageSelectedReq: null })
  } catch (err) {
    patch({
      error: translateErrorMessage(err && err.message ? String(err.message) : 'Failed to load request logs', store.lang),
    })
  }
}

export async function fetchUsagePricing() {
  try {
    const json = await getJson('/usage/pricing')
    const cfg = (json && json.config) || null
    const cat = (json && Array.isArray(json.catalog) && json.catalog) || []
    patch({
      usagePricingConfig: cfg,
      usagePricingCatalog: cat,
      usageFxDraft: cfg ? String(cfg.usdToCnyRate ?? 7.2) : store.usageFxDraft,
    })
  } catch {
    // Optional pricing endpoint failure falls back smoothly.
  }
}

export async function runUsageCalc(overrides = {}) {
  try {
    const body = {
      provider: overrides.provider !== undefined ? overrides.provider : store.usageCalcProvider,
      model: overrides.model !== undefined ? overrides.model : store.usageCalcModel,
      input: Number(overrides.input !== undefined ? overrides.input : store.usageCalcIn) || 0,
      output: Number(overrides.output !== undefined ? overrides.output : store.usageCalcOut) || 0,
      cacheRead: Number(overrides.cacheRead !== undefined ? overrides.cacheRead : store.usageCalcCr) || 0,
      cacheWrite: Number(overrides.cacheWrite !== undefined ? overrides.cacheWrite : store.usageCalcCw) || 0,
      multiplierOverride: Number(overrides.mult !== undefined ? overrides.mult : store.usageCalcMult),
      peakMode: overrides.peakMode !== undefined ? overrides.peakMode : store.usageCalcPeakMode,
    }
    const json = await postJsonRaw('/usage/calc', body)
    if (json && json.result) patch({ usageCalcResult: json.result })
  } catch (err) {
    patch({
      error: translateErrorMessage(err && err.message ? String(err.message) : 'Calculation failed', store.lang),
    })
  }
}

export async function saveUsagePricingPatch(nextPatch) {
  patch({ busyKey: 'save-pricing', error: '', notice: '' })
  try {
    const json = await postJsonRaw('/usage/pricing/save', nextPatch)
    const cfg = (json && json.config) || null
    patch({
      busyKey: '',
      usagePricingConfig: cfg,
      usageFxDraft: cfg ? String(cfg.usdToCnyRate ?? 7.2) : store.usageFxDraft,
      notice: (COPY[store.lang] || COPY.zh).usageSavedPricingToast,
    })
    await Promise.all([
      fetchUsage(store.usageRange, store.usageProject, false),
      fetchUsageRequests({ page: 1 }),
      runUsageCalc(),
    ])
  } catch (err) {
    patch({
      busyKey: '',
      error: translateErrorMessage(err && err.message ? String(err.message) : 'Failed to save pricing', store.lang),
    })
  }
}

export async function fetchUsage(rangeOverride, projectOverride, forceRefresh = false) {
  const nextRange = rangeOverride !== undefined ? rangeOverride : store.usageRange
  const nextProject = projectOverride !== undefined ? projectOverride : store.usageProject
  const rangeChanged = rangeOverride !== undefined && rangeOverride !== store.usageRange
  const syncedGrain =
    nextRange === '24h'
      ? '24h'
      : nextRange === '7d'
        ? '7d'
        : nextRange === '30d'
          ? '30d'
          : store.usageDistGrain === '12w'
            ? '12w'
            : '30d'
  patch({
    busyKey: 'load-usage',
    usageLoaded: true,
    usageRange: nextRange,
    usageProject: nextProject,
    usageHoverText: '',
    usageBarHoverText: '',
    usageSelectedBarKey: '',
    usageBarDrillOpen: false,
    usageDistHoverText: '',
    ...(rangeChanged ? { usageDistGrain: syncedGrain } : {}),
  })
  try {
    const params = new URLSearchParams()
    params.set('range', nextRange || 'all')
    if (nextProject) params.set('project', nextProject)
    if (forceRefresh) params.set('refresh', '1')
    const [json] = await Promise.all([
      getJson(`/usage?${params.toString()}`),
      fetchUsagePricing(),
      fetchUsageRequests({ range: nextRange, project: nextProject, page: 1, forceRefresh }),
    ])
    patch({
      busyKey: '',
      usageData: json,
      usagePricingConfig: (json && json.pricing) || store.usagePricingConfig,
      usageFxDraft:
        json && json.pricing ? String(json.pricing.usdToCnyRate ?? 7.2) : store.usageFxDraft,
    })
  } catch (err) {
    patch({
      busyKey: '',
      error: translateErrorMessage(err && err.message ? String(err.message) : 'Failed to load usage stats', store.lang),
    })
  }
}
