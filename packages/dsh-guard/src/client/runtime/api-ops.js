import { translateErrorMessage, translateTicketStatus } from '../i18n/index.js'
import { getJson, postAction, postJsonRaw } from './api-core.js'
import { curCopy, patch, setCardFeedback, store } from './store.js'

export async function fetchScenes(targetProfile) {
  patch({ busyKey: 'load-scenes', scenesLoaded: true })
  try {
    const q = targetProfile ? `?target=${encodeURIComponent(targetProfile)}` : ''
    const json = await getJson(`/scenes${q}`)
    patch({ busyKey: '', scenesData: json })
  } catch (err) {
    patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Failed to load scenes', store.lang) })
  }
}

export async function previewScene(sceneId, targetProfile) {
  patch({ busyKey: `scene-preview-${sceneId}`, error: '', notice: '' })
  try {
    const json = await postJsonRaw('/scenes/preview', { sceneId, target: targetProfile })
    patch({ busyKey: '', scenePreview: json })
  } catch (err) {
    patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Scene preview failed', store.lang) })
  }
}

export async function applySceneAction(sceneId, targetProfile) {
  const json = await postAction(
    '/scenes/apply',
    { sceneId, target: targetProfile },
    `scene-apply-${sceneId}`,
    (r, t) => (store.lang === 'en' ? t.sceneAppliedToast(sceneId) : (r.restartHint || t.sceneAppliedToast(sceneId))),
  )
  if (json) {
    patch({ scenePreview: null, scenesLoaded: false, opsLoaded: false })
    fetchScenes(targetProfile)
  }
}

export async function saveSceneAction(targetProfile) {
  const id = store.draftSceneId.trim()
  const name = store.draftSceneName.trim() || id
  const json = await postAction(
    '/scenes/save',
    { id, name, target: targetProfile, captureCurrent: true },
    'scene-save',
    (r, t) => t.sceneSavedToast(r.scene ? r.scene.name : id),
  )
  if (json) {
    patch({ showSaveScene: false, draftSceneId: '', draftSceneName: '', scenesLoaded: false })
    fetchScenes(targetProfile)
  }
}

export async function deleteSceneAction(sceneId, targetProfile) {
  const json = await postAction(
    '/scenes/delete',
    { sceneId },
    `scene-del-${sceneId}`,
    (_r, t) => t.sceneDeletedToast(sceneId),
  )
  if (json) {
    patch({
      scenePreview: store.scenePreview && store.scenePreview.scene && store.scenePreview.scene.id === sceneId ? null : store.scenePreview,
      scenesLoaded: false,
    })
    fetchScenes(targetProfile)
  }
}

export async function fetchLogRadar(hours = store.logHours || 168) {
  patch({ busyKey: 'load-logs', error: '' })
  try {
    const json = await getJson(`/logs/radar?hours=${encodeURIComponent(hours)}`)
    patch({ busyKey: '', logsData: json, logHours: hours })
  } catch (err) {
    patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Failed to scan logs', store.lang) })
  }
}

export async function fetchRouting(targetProfile) {
  patch({ busyKey: 'load-routing', routingLoaded: true })
  try {
    const q = targetProfile ? `?target=${encodeURIComponent(targetProfile)}` : ''
    const json = await getJson(`/routing${q}`)
    patch({ busyKey: '', routingData: json })
  } catch (err) {
    patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Failed to load routing', store.lang) })
  }
}

export async function toggleModelState(targetProfile, providerId, modelId, disabled) {
  const json = await postAction(
    '/routing/model-toggle',
    { target: targetProfile, providerId, modelId, disabled },
    `model-${providerId}-${modelId}`,
    (r) =>
      store.lang === 'en'
        ? `${disabled ? 'Disabled' : 'Enabled'} model ${providerId}/${modelId} (restart DSH to take effect)`
        : (r.restartHint || r.message || ''),
    `prov:${providerId}`,
  )
  if (json) fetchRouting(targetProfile)
}

export async function saveProviderTuning(targetProfile, providerId) {
  const json = await postAction(
    '/routing/tune',
    {
      target: targetProfile,
      providerId,
      reasoning: store.draftReasoning || 'default',
      cacheRetention: store.draftCacheRetention || 'default',
    },
    `tune-${providerId}`,
    (r) =>
      store.lang === 'en'
        ? `Updated routing tuning for ${providerId}`
        : (r.restartHint || r.message || ''),
    `prov:${providerId}`,
  )
  if (json) {
    patch({ tuneProviderId: '' })
    fetchRouting(targetProfile)
  }
}

export async function fetchBaseline(targetProfile) {
  patch({ busyKey: 'load-baseline', error: '' })
  try {
    const q = targetProfile ? `?target=${encodeURIComponent(targetProfile)}` : ''
    const json = await getJson(`/baseline${q}`)
    patch({ busyKey: '', baselineData: json })
  } catch (err) {
    patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Baseline audit failed', store.lang) })
  }
}

export async function exportBlueprintAction(targetProfile, mode) {
  const t = curCopy()
  patch({ busyKey: `bp-export-${mode}`, error: '', notice: '' })
  setCardFeedback('blueprint', '', '')
  try {
    const q = `?target=${encodeURIComponent(targetProfile)}${mode === 'save' ? '&save=1' : ''}`
    const json = await getJson(`/blueprint/export${q}`)
    const bpText = JSON.stringify(json.blueprint, null, 2)
    if (mode === 'download' && typeof document !== 'undefined' && typeof Blob !== 'undefined') {
      const blob = new Blob([bpText + '\n'], { type: 'application/json' })
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = `dsh-blueprint-${targetProfile}.json`
      document.body.appendChild(a)
      a.click()
      document.body.removeChild(a)
      setTimeout(() => URL.revokeObjectURL(url), 1000)
      const msg = t.bpDownloadedToast(targetProfile)
      patch({ busyKey: '', notice: msg })
      setCardFeedback('blueprint', 'ok', msg)
    } else if (mode === 'copy') {
      let copied = false
      if (typeof navigator !== 'undefined' && navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
        try {
          await navigator.clipboard.writeText(bpText)
          copied = true
        } catch {
          copied = false
        }
      }
      if (!copied && typeof document !== 'undefined' && document.body) {
        try {
          const ta = document.createElement('textarea')
          ta.value = bpText
          ta.setAttribute('readonly', '')
          ta.style.position = 'fixed'
          ta.style.opacity = '0'
          document.body.appendChild(ta)
          ta.select()
          copied = document.execCommand('copy')
          document.body.removeChild(ta)
        } catch {
          copied = false
        }
      }
      if (copied) {
        const msg = t.bpCopiedToast(targetProfile)
        patch({ busyKey: '', notice: msg })
        setCardFeedback('blueprint', 'ok', msg)
      } else {
        const msg = t.bpCopiedFallbackToast(targetProfile)
        patch({ busyKey: '', showBlueprintImport: true, blueprintDraftJson: bpText, blueprintPlan: null, notice: msg })
        setCardFeedback('blueprint', 'ok', msg)
      }
    } else {
      const msg = t.bpSavedToast(json.blueprint.providers.length, json.blueprint.integritySha256.slice(0, 10))
      patch({ busyKey: '', notice: msg })
      setCardFeedback('blueprint', 'ok', msg)
    }
  } catch (err) {
    const msg = translateErrorMessage(err && err.message ? String(err.message) : 'Blueprint export failed', store.lang)
    patch({ busyKey: '', error: msg })
    setCardFeedback('blueprint', 'err', msg)
  }
}

export async function previewBlueprintAction(targetProfile) {
  const t = curCopy()
  patch({ busyKey: 'bp-preview', error: '', notice: '' })
  setCardFeedback('blueprint', '', '')
  try {
    const parsed = JSON.parse(store.blueprintDraftJson || '{}')
    const sections = Object.keys(store.blueprintSections).filter((k) => store.blueprintSections[k])
    const json = await postJsonRaw('/blueprint/preview', {
      target: targetProfile,
      blueprint: parsed,
      sections,
      overwrite: Boolean(store.blueprintOverwrite),
    })
    patch({ busyKey: '', blueprintPlan: json })
    setCardFeedback(
      'blueprint',
      'ok',
      json.totalChanges === 0
        ? t.bpPreHeader(targetProfile === 'desktop' ? t.desktopTrack : t.webTrack, 0)
        : t.bpPreHeader(targetProfile === 'desktop' ? t.desktopTrack : t.webTrack, json.totalChanges),
    )
  } catch (err) {
    const msg = translateErrorMessage(err && err.message ? String(err.message) : t.bpPreviewFailedToast, store.lang)
    patch({ busyKey: '', error: msg, blueprintPlan: null })
    setCardFeedback('blueprint', 'err', msg)
  }
}

export async function applyBlueprintAction(targetProfile) {
  const t = curCopy()
  try {
    const parsed = JSON.parse(store.blueprintDraftJson || '{}')
    const sections = Object.keys(store.blueprintSections).filter((k) => store.blueprintSections[k])
    const json = await postAction(
      '/blueprint/import',
      {
        target: targetProfile,
        blueprint: parsed,
        sections,
        overwrite: Boolean(store.blueprintOverwrite),
      },
      'bp-import',
      (r) =>
        store.lang === 'en'
          ? `Imported blueprint into ${targetProfile} (${r.totalChanges || 0} change(s); snapshot ${r.preSnapshotId || ''})`
          : (r.restartHint || r.message || ''),
      'blueprint',
    )
    if (json) {
      patch({ blueprintPlan: json, routingLoaded: false, opsLoaded: false })
      fetchBaseline(targetProfile)
    }
  } catch (err) {
    const msg = translateErrorMessage(err && err.message ? String(err.message) : t.bpImportFailedToast, store.lang)
    patch({ busyKey: '', error: msg })
    setCardFeedback('blueprint', 'err', msg)
  }
}

export async function fetchOpsBundle() {
  patch({ busyKey: 'load-ops', opsLoaded: true })
  const hours = store.logHours || 168
  const activeProf =
    (store.data && (store.data.activeProfile || (store.data.health && store.data.health.activeProfile))) || ''
  const [stRes, logRes, baseRes, plansRes, ticketsRes] = await Promise.allSettled([
    getJson('/storage'),
    getJson(`/logs/radar?hours=${encodeURIComponent(hours)}`),
    getJson(`/baseline${activeProf ? `?target=${encodeURIComponent(activeProf)}` : ''}`),
    getJson('/contract/plans'),
    getJson(`/contract/tickets${activeProf ? `?target=${encodeURIComponent(activeProf)}` : ''}`),
  ])
  const updates = { busyKey: '' }
  if (stRes.status === 'fulfilled') updates.storageData = stRes.value
  else updates.error = translateErrorMessage(stRes.reason ? String(stRes.reason.message || stRes.reason) : 'Storage inspect failed', store.lang)
  if (logRes.status === 'fulfilled') updates.logsData = logRes.value
  else if (!updates.error) updates.error = translateErrorMessage(logRes.reason ? String(logRes.reason.message || logRes.reason) : 'Log radar failed', store.lang)
  if (baseRes.status === 'fulfilled') updates.baselineData = baseRes.value
  if (plansRes.status === 'fulfilled') updates.plansData = plansRes.value
  if (ticketsRes.status === 'fulfilled') updates.ticketsData = ticketsRes.value
  patch(updates)
}

export async function syncSummaryProjection(target) {
  patch({ busyKey: 'contract-summary', error: '', notice: '' })
  try {
    const res = await getJson(`/contract/summary?refresh=1&target=${encodeURIComponent(target)}`)
    const copy = curCopy()
    const plansCnt = res.summary?.contract?.pendingPlans || 0
    const tktCnt = res.summary?.contract?.openTickets || 0
    const msg = copy.contractSummarySyncedToast(plansCnt, tktCnt)
    patch({ busyKey: '', contractSummaryData: res.summary || null, notice: msg })
    setCardFeedback('contract', 'ok', msg)
  } catch (err) {
    const msg = translateErrorMessage(err && err.message ? String(err.message) : 'Summary sync failed', store.lang)
    patch({ busyKey: '', error: msg })
    setCardFeedback('contract', 'err', msg)
  }
}

export async function createContractPlanAction(target) {
  const op = store.planOpDraft || 'scene-apply'
  const params = op === 'scene-apply' ? { sceneId: store.planSceneDraft || 'lean-coding' } : {}
  const json = await postAction(
    '/contract/plans/create',
    {
      operation: op,
      target,
      params,
      reason: store.planReasonDraft.trim(),
      requestedBy: 'companion-ui',
    },
    'contract-plan-create',
    (r, copy) => copy.contractPlanCreatedToast(r.plan?.planId || ''),
    'contract',
  )
  if (json && json.ok) {
    patch({ showCreatePlan: false, planReasonDraft: '', opsLoaded: false })
    fetchOpsBundle()
  }
}

export async function approveContractPlanAction(planId) {
  const json = await postAction(
    '/contract/plans/approve',
    { planId, approvedBy: 'user' },
    `plan-approve-${planId}`,
    (r, copy) => copy.contractPlanApprovedToast(planId, r.rollbackSnapshotId || ''),
    'contract',
  )
  if (json && json.ok) {
    patch({ opsLoaded: false, scenesLoaded: false, routingLoaded: false })
    fetchOpsBundle()
  }
}

export async function cancelContractPlanAction(planId) {
  const json = await postAction(
    '/contract/plans/cancel',
    { planId, cancelledBy: 'user' },
    `plan-cancel-${planId}`,
    (_r, copy) => copy.contractPlanCancelledToast(planId),
    'contract',
  )
  if (json && json.ok) {
    patch({ opsLoaded: false })
    fetchOpsBundle()
  }
}

export async function createContractTicketAction(target, overrideInput = null) {
  const payload = overrideInput || {
    category: store.ticketCatDraft || 'host-restart',
    priority: store.ticketPriDraft || 'normal',
    target,
    title: store.ticketTitleDraft.trim(),
    detail: store.ticketDetailDraft.trim(),
  }
  const json = await postAction(
    '/contract/tickets/create',
    payload,
    'contract-ticket-create',
    (r, copy) => copy.contractTicketCreatedToast(r.ticket?.ticketId || '', Boolean(r.deduplicated)),
    'contract',
  )
  if (json && json.ok) {
    patch({ showCreateTicket: false, ticketTitleDraft: '', ticketDetailDraft: '', opsLoaded: false })
    fetchOpsBundle()
  }
}

export async function updateContractTicketAction(ticketId, status) {
  const json = await postAction(
    '/contract/tickets/update',
    { ticketId, status },
    `ticket-${ticketId}-${status}`,
    (r, copy) => copy.contractTicketUpdatedToast(ticketId, translateTicketStatus(r.ticket?.status || status, store.lang)),
    'contract',
  )
  if (json && json.ok) {
    patch({ opsLoaded: false })
    fetchOpsBundle()
  }
}

export async function previewStoragePlan() {
  const buckets = Object.keys(store.selectedBuckets).filter((k) => store.selectedBuckets[k])
  patch({ busyKey: 'storage-dry-run', error: '', notice: '' })
  try {
    const json = await postJsonRaw('/storage/recycle', {
      buckets,
      minAgeDays: Number(store.storageMinAge) || 0,
      dryRun: true,
    })
    patch({ busyKey: '', storagePlan: json })
  } catch (err) {
    patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Storage dry-run failed', store.lang) })
  }
}

export async function executeRecycle() {
  const buckets = Object.keys(store.selectedBuckets).filter((k) => store.selectedBuckets[k])
  const json = await postAction(
    '/storage/recycle',
    { buckets, minAgeDays: Number(store.storageMinAge) || 0, dryRun: false },
    'storage-recycle',
    (r) =>
      store.lang === 'en'
        ? `Moved ${r.movedCount || 0} file(s) to reversible recycle bin`
        : (r.message || ''),
  )
  if (json) {
    patch({ storagePlan: null, opsLoaded: false })
    fetchOpsBundle()
  }
}

export async function restoreRecycle(batchId) {
  const json = await postAction(
    '/storage/restore',
    { batchId },
    `storage-restore-${batchId}`,
    (r) =>
      store.lang === 'en'
        ? `Restored ${r.restoredCount || 0} file(s) from batch ${batchId}`
        : (r.message || ''),
  )
  if (json) {
    patch({ storagePlan: null, opsLoaded: false })
    fetchOpsBundle()
  }
}

export async function fetchProfileDiff(source, target) {
  patch({ busyKey: 'load-diff', error: '', notice: '' })
  try {
    const json = await getJson(`/profile-diff?source=${encodeURIComponent(source)}&target=${encodeURIComponent(target)}`)
    patch({ busyKey: '', diffData: json })
  } catch (err) {
    patch({ busyKey: '', error: translateErrorMessage(err && err.message ? String(err.message) : 'Profile diff failed', store.lang) })
  }
}

export async function syncDiffSections(source, target) {
  const sections = Object.keys(store.syncSections).filter((k) => store.syncSections[k])
  const json = await postAction(
    '/profile-sync',
    { source, target, sections },
    'sync-merge',
    (r, t) =>
      store.lang === 'en'
        ? t.syncDoneToast(source, target, r.changeCount || 0)
        : (r.restartHint || t.syncDoneToast(source, target, r.changeCount || 0)),
  )
  if (json) {
    patch({ routingLoaded: false, opsLoaded: false })
    fetchProfileDiff(source, target)
  }
}
