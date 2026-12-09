import { calculateRequestCost, collectUsageStats, listBuiltInPricingCatalog, loadPricingConfig, normalizeUsageRange, queryUsageRequests, resolveDshHome, sanitizePricingConfig, savePricingConfig } from '../inspector.mjs'
import { makeGetRoute, makePostRoute } from './helpers.mjs'

export function buildUsageRoutes(ctx) {
  return [
    makeGetRoute(ctx, '/usage', async (searchParams) => {
      const dshHome = resolveDshHome()
      const range = normalizeUsageRange(searchParams.get('range') || 'all')
      const project = String(searchParams.get('project') || '').trim()
      const limitLogs = searchParams.get('limit') ? Number(searchParams.get('limit')) : 200
      const forceRefresh = searchParams.get('refresh') === '1' || searchParams.get('refresh') === 'true'
      return collectUsageStats({ dshHome, range, project, limitLogs, forceRefresh })
    }),

    makeGetRoute(ctx, '/usage/requests', async (searchParams) => {
      const dshHome = resolveDshHome()
      const range = normalizeUsageRange(searchParams.get('range') || 'all')
      const project = String(searchParams.get('project') || '').trim()
      const provider = String(searchParams.get('provider') || '').trim()
      const model = String(searchParams.get('model') || '').trim()
      const status = String(searchParams.get('status') || 'all').trim()
      const search = String(searchParams.get('q') || searchParams.get('search') || '').trim()
      const page = searchParams.get('page') ? Number(searchParams.get('page')) : 1
      const pageSize = searchParams.get('pageSize') ? Number(searchParams.get('pageSize')) : 25
      const forceRefresh = searchParams.get('refresh') === '1' || searchParams.get('refresh') === 'true'
      return queryUsageRequests({
        dshHome,
        range,
        project,
        provider,
        model,
        status,
        search,
        page,
        pageSize,
        forceRefresh,
      })
    }),

    makeGetRoute(ctx, '/usage/pricing', async () => {
      const dshHome = resolveDshHome()
      return {
        config: loadPricingConfig(dshHome),
        catalog: listBuiltInPricingCatalog(),
      }
    }),

    makePostRoute(ctx, '/usage/pricing/save', async (body) => {
      const dshHome = resolveDshHome()
      const config = savePricingConfig(dshHome, body)
      return { config }
    }),

    makePostRoute(ctx, '/usage/calc', async (body) => {
      const dshHome = resolveDshHome()
      const baseCfg = loadPricingConfig(dshHome)
      const calcCfg = sanitizePricingConfig({
        ...baseCfg,
        ...(body.currency ? { currency: body.currency } : {}),
        ...(body.usdToCnyRate !== undefined ? { usdToCnyRate: body.usdToCnyRate } : {}),
        ...(body.useOfficialCny !== undefined ? { useOfficialCny: body.useOfficialCny } : {}),
        ...(body.peakPricingEnabled !== undefined ? { peakPricingEnabled: body.peakPricingEnabled } : {}),
      })
      const result = calculateRequestCost(
        {
          provider: body.provider || '',
          model: body.model || '',
          input: body.input || 0,
          output: body.output || 0,
          cacheRead: body.cacheRead || 0,
          cacheWrite: body.cacheWrite || 0,
          atMs: body.atMs || Date.now(),
          peakMode: body.peakMode || 'auto',
          customRates: body.customRates || null,
          multiplierOverride: body.multiplierOverride,
        },
        calcCfg,
      )
      return { result, config: calcCfg }
    }),
  ]
}
