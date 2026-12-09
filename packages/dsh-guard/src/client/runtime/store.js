import { COPY } from '../i18n/index.js'
import { React } from '../react-runtime.js'

export const store = {
  lang: 'zh',
  tab: 'overview',
  search: '',
  skillSearch: '',
  loading: false,
  busyKey: '',
  error: '',
  notice: '',
  data: null,
  checkedAt: 0,
  editProviderKey: '',
  draftSecret: '',
  showAddKey: false,
  newKeyName: '',
  newKeySecret: '',
  expandedSnaps: {},
  mcpProbes: {},
  editMcpId: '',
  draftMcpTimeout: '',
  scenesLoaded: false,
  scenesData: null,
  scenePreview: null,
  showSaveScene: false,
  draftSceneId: '',
  draftSceneName: '',
  opsLoaded: false,
  storageData: null,
  storagePlan: null,
  selectedBuckets: { cache: true, 'profile-bak': true },
  storageMinAge: 0,
  logsData: null,
  logHours: 168,
  diffData: null,
  syncSource: '',
  syncTarget: '',
  syncSections: { 'llm-providers': true, 'mcp-servers': true, permissions: true },
  routingLoaded: false,
  routingData: null,
  tuneProviderId: '',
  draftReasoning: '',
  draftCacheRetention: '',
  modelsProviderId: '',
  baselineData: null,
  showBaselineDetails: false,
  showBlueprintImport: false,
  blueprintDraftJson: '',
  blueprintOverwrite: false,
  blueprintSections: { providers: true, 'mcp-servers': true, permissions: true, skills: true },
  blueprintPlan: null,
  cardFeedback: {},
  plansData: null,
  ticketsData: null,
  contractSummaryData: null,
  showCreatePlan: false,
  planOpDraft: 'scene-apply',
  planSceneDraft: 'lean-coding',
  planReasonDraft: '',
  showCreateTicket: false,
  ticketCatDraft: 'host-restart',
  ticketPriDraft: 'normal',
  ticketTitleDraft: '',
  ticketDetailDraft: '',
  usageLoaded: false,
  usageData: null,
  usageRange: 'all',
  usageProject: '',
  usageSubTab: 'overview',
  usageCostMetric: 'cost',
  usageChartGrain: 'hourly',
  usageLogTab: 'requests',
  usageProviderFilter: '',
  usageHoverText: '',
  usageBarHoverText: '',
  usageDistMetric: 'tokens',
  usageDistGrain: '30d',
  usageSelectedBarKey: '',
  usageBarDrillOpen: false,
  usageScopeOpen: false,
  usageDistHoverText: '',
  usageReqData: null,
  usageReqPage: 1,
  usageReqStatus: 'all',
  usageReqProvider: '',
  usageReqSearch: '',
  usageReqCompactCols: false,
  usageSelectedReq: null,
  usagePricingConfig: null,
  usagePricingCatalog: [],
  usageFxDraft: '7.2',
  usageMultProvDraft: 'deepseek-official',
  usageMultValDraft: '1.0',
  usageOvKeyDraft: '',
  usageOvInDraft: '0',
  usageOvOutDraft: '0',
  usageOvCrDraft: '0',
  usageOvCwDraft: '0',
  usageOvCurDraft: 'USD',
  usageOvMultDraft: '1.0',
  usageOvFreeDraft: false,
  usageCalcModel: 'deepseek-v4.1-flash',
  usageCalcProvider: 'deepseek-official',
  usageCalcIn: '10000',
  usageCalcOut: '2000',
  usageCalcCr: '100000',
  usageCalcCw: '0',
  usageCalcMult: '1.0',
  usageCalcPeakMode: 'auto',
  usageCalcResult: null,
}

export const listeners = new Set()

export function notify() {
  for (const listener of listeners) {
    try {
      listener()
    } catch {
      // Ignore unmounted subscriber errors cleanly.
    }
  }
}

export function patch(next) {
  Object.assign(store, next)
  notify()
}

export function useStore() {
  const [, setTick] = React.useState(0)
  React.useEffect(() => {
    const listener = () => setTick((v) => v + 1)
    listeners.add(listener)
    return () => listeners.delete(listener)
  }, [])
  return store
}

export async function readJsonResponse(res) {
  const text = await res.text()
  if (!text) return { json: null, rawText: '' }
  try {
    return { json: JSON.parse(text), rawText: text }
  } catch {
    return { json: null, rawText: text }
  }
}

export function buildHttpErrorMessage(res, parsed) {
  if (parsed && parsed.json && (parsed.json.error || parsed.json.message)) {
    return String(parsed.json.error || parsed.json.message)
  }
  const snippet = parsed && parsed.rawText ? String(parsed.rawText).trim().slice(0, 120) : ''
  return snippet ? `HTTP ${res.status}: ${snippet}` : `HTTP ${res.status}`
}

export function curCopy() {
  return COPY[store.lang] || COPY.zh
}

export function setCardFeedback(scope, tone, text) {
  if (!scope) return
  const next = { ...(store.cardFeedback || {}) }
  if (!text) delete next[scope]
  else next[scope] = { tone, text }
  patch({ cardFeedback: next })
}
