import {
  PACKAGE_VERSION,
  buildHealthSummaryProjection,
  collectUsageStats,
  inspectModelRouting,
  inspectSecurityBaseline,
  listChangePlans,
  listEscalationTickets,
  normalizeProfileTarget,
  normalizeUsageRange,
  readHealthSummaryProjection,
  resolveDshHome,
  writeHealthSummaryProjection,
} from './inspector.mjs';

export const GUARD_SERVICE_API_VERSION = 'dsh-guard.service/v1';
export const GUARD_SATELLITE_ID = 'dsh-guard';
export const GUARD_PIPE_A_PROVIDER_ID = 'dsh-guard:status';

const SUMMARY_DISK_STALE_MS = 5 * 60 * 1000;
const EVENT_WRITE_THROTTLE_MS = 15 * 1000;
const BRIEF_MAX_CHARS = 320;

function formatCompactNum(n) {
  const v = Number(n) || 0;
  if (v >= 1_000_000_000) return `${(v / 1_000_000_000).toFixed(2)}B`;
  if (v >= 1_000_000) return `${(v / 1_000_000).toFixed(1)}M`;
  if (v >= 1_000) return `${(v / 1_000).toFixed(1)}K`;
  return String(Math.round(v));
}

function resolveTargetArg(target, fallbackProfile) {
  return normalizeProfileTarget(target) || fallbackProfile || 'web';
}

export function createGuardPublicService({ ctx = null, activeProfile = 'web', cacheTtlMs = 30_000 } = {}) {
  const defaultProfile = normalizeProfileTarget(activeProfile) || 'web';
  const ttlMs = Number.isFinite(Number(cacheTtlMs)) && Number(cacheTtlMs) >= 0 ? Number(cacheTtlMs) : 30_000;

  const healthCache = new Map();
  const usageCache = new Map();
  const listeners = new Set();
  const invalidateHooks = new Set();

  const bridgeState = {
    apiVersion: GUARD_SERVICE_API_VERSION,
    connected: false,
    chiefApiVersion: '',
    satelliteId: GUARD_SATELLITE_ID,
    pipeAProviderId: GUARD_PIPE_A_PROVIDER_ID,
    connectedAt: null,
    lastPipeACollectAt: null,
    lastSummaryWriteAt: null,
    lastEventType: null,
    lastEventAt: null,
    lastInvalidatedAt: null,
  };

  let lastDiskWriteMs = 0;

  function notifyListeners(event) {
    for (const fn of Array.from(listeners)) {
      try {
        fn(event);
      } catch {
        // Ignore subscriber failures so one broken consumer cannot affect others.
      }
    }
  }

  function refreshDiskSummaryIfStale(dshHome, target, force = false) {
    try {
      const cachedDisk = readHealthSummaryProjection(dshHome);
      const genMs = cachedDisk.ok && cachedDisk.summary ? Date.parse(cachedDisk.summary.generatedAt || '') : NaN;
      const stale =
        force ||
        !cachedDisk.ok ||
        !Number.isFinite(genMs) ||
        Date.now() - genMs > SUMMARY_DISK_STALE_MS ||
        cachedDisk.summary?.activeProfile !== target;
      if (stale) {
        const res = writeHealthSummaryProjection(dshHome, { target, ctx });
        if (res && res.ok) {
          lastDiskWriteMs = Date.now();
          bridgeState.lastSummaryWriteAt = res.summary?.generatedAt || new Date(lastDiskWriteMs).toISOString();
        }
        return res?.summary || null;
      }
      return cachedDisk.summary || null;
    } catch {
      return null;
    }
  }

  function getHealthSummary({ target, force = false, write = false } = {}) {
    const t = resolveTargetArg(target, defaultProfile);
    const dshHome = resolveDshHome();
    if (write === true) {
      const written = writeHealthSummaryProjection(dshHome, { target: t, ctx });
      const summary = written.summary;
      lastDiskWriteMs = Date.now();
      bridgeState.lastSummaryWriteAt = summary.generatedAt || new Date(lastDiskWriteMs).toISOString();
      healthCache.set(t, { at: Date.now(), value: summary });
      return summary;
    }

    const hit = healthCache.get(t);
    if (!force && hit && Date.now() - hit.at < ttlMs) {
      return hit.value;
    }

    const summary = buildHealthSummaryProjection(dshHome, { target: t, ctx });
    healthCache.set(t, { at: Date.now(), value: summary });
    refreshDiskSummaryIfStale(dshHome, t, false);
    return summary;
  }

  function getUsageSummary({ range = '24h', project = '', force = false } = {}) {
    const normRange = normalizeUsageRange(range || '24h');
    const projFilter = String(project || '').trim();
    const cacheKey = `${normRange}::${projFilter}`;
    const hit = usageCache.get(cacheKey);
    if (!force && hit && Date.now() - hit.at < ttlMs) {
      return hit.value;
    }

    const dshHome = resolveDshHome();
    const report = collectUsageStats({
      dshHome,
      range: normRange,
      project: projFilter,
      forceRefresh: force === true,
    });
    const out = {
      ok: Boolean(report && report.ok),
      range: report?.range || normRange,
      sessions: Number(report?.overview?.sessions || 0),
      messages: Number(report?.overview?.messages || 0),
      totalTokens: Number(report?.overview?.totalTokens || 0),
      realConsumedTokens: Number(report?.costSummary?.realConsumedTokens || 0),
      cacheHitRate: Number(report?.overview?.cacheHitRate || 0),
      totalCostUsd: Number(report?.costSummary?.totalCostUsd || 0),
      totalCostCny: Number(report?.costSummary?.totalCostCny || 0),
      currency: String(report?.costSummary?.currency || report?.currency || 'USD'),
      topModel: String(report?.overview?.topModel || ''),
      requestLogTotal: Number(report?.requestLogTotal || 0),
      generatedAt: report?.generatedAt || new Date().toISOString(),
    };
    usageCache.set(cacheKey, { at: Date.now(), value: out });
    return out;
  }

  function getRoutingSummary({ target } = {}) {
    const t = resolveTargetArg(target, defaultProfile);
    const dshHome = resolveDshHome();
    const routing = inspectModelRouting(dshHome, { target: t, ctx });
    return {
      ok: Boolean(routing && routing.ok),
      target: t,
      summary: routing?.summary || {
        providerCount: 0,
        activeModels: 0,
        totalModels: 0,
        errorCount: 0,
        warnCount: 0,
        orphanCredentialCount: 0,
      },
    };
  }

  function getBaselineSummary({ target } = {}) {
    const t = resolveTargetArg(target, defaultProfile);
    const dshHome = resolveDshHome();
    const baseline = inspectSecurityBaseline(dshHome, { target: t, ctx });
    return {
      ok: Boolean(baseline && baseline.ok),
      target: t,
      posture: String(baseline?.posture || 'balanced'),
      counts: {
        high: Number(baseline?.counts?.high || 0),
        warn: Number(baseline?.counts?.warn || 0),
        pass: Number(baseline?.counts?.pass || 0),
      },
    };
  }

  function listPlans({ status, limit = 20 } = {}) {
    return listChangePlans(resolveDshHome(), { status, limit });
  }

  function listTickets({ status, limit = 20 } = {}) {
    return listEscalationTickets(resolveDshHome(), { status, limit });
  }

  function getBridgeStatus() {
    return Object.freeze({ ...bridgeState });
  }

  function getSnapshot({ target, usageRange = '24h', force = false } = {}) {
    const t = resolveTargetArg(target, defaultProfile);
    const health = getHealthSummary({ target: t, force });
    const usage = getUsageSummary({ range: usageRange, force });
    return {
      ok: true,
      apiVersion: GUARD_SERVICE_API_VERSION,
      version: PACKAGE_VERSION,
      activeProfile: defaultProfile,
      target: t,
      generatedAt: new Date().toISOString(),
      health,
      usage,
      contract: {
        pendingPlans: Number(health?.contract?.pendingPlans || 0),
        openTickets: Number(health?.contract?.openTickets || 0),
      },
      bridge: getBridgeStatus(),
    };
  }

  function formatBriefForCoordinator({ target, usageRange = '24h', force = false } = {}) {
    const t = resolveTargetArg(target, defaultProfile);
    const health = getHealthSummary({ target: t, force });
    const usage = getUsageSummary({ range: usageRange, force });

    const issues = Array.isArray(health?.issues) ? health.issues.slice(0, 2).filter(Boolean) : [];
    const statusPart = health?.healthy
      ? '健康'
      : `异常(${health?.issues?.length || issues.length || 1}${issues.length ? `: ${issues.join('; ')}` : ''})`;

    const ctxPart = health?.context
      ? `上下文=${health.context.level}(~${formatCompactNum(health.context.estimatedBaseTokens)}tok,MCP=${health.context.enabledMcps || 0})`
      : '上下文=unknown';

    const secPart = `路由err=${health?.routing?.errorCount || 0}/基线high=${health?.baseline?.highCount || 0}`;
    const sym = usage.currency === 'CNY' ? '¥' : '$';
    const costVal = usage.currency === 'CNY' ? usage.totalCostCny : usage.totalCostUsd;
    const usagePart = `${usage.range}=${formatCompactNum(usage.totalTokens)}tok(${sym}${Number(costVal || 0).toFixed(2)})`;
    const contractPart = `待审单=${health?.contract?.pendingPlans || 0}/工单=${health?.contract?.openTickets || 0}`;

    let brief = `[DSHGuard/${t}] ${statusPart} | ${ctxPart} | ${secPart} | ${usagePart} | ${contractPart}`;
    if (brief.length > BRIEF_MAX_CHARS) {
      brief = `${brief.slice(0, BRIEF_MAX_CHARS - 1)}…`;
    }
    return brief;
  }

  function subscribe(fn) {
    if (typeof fn !== 'function') return () => {};
    listeners.add(fn);
    return () => listeners.delete(fn);
  }

  function invalidate(reason = 'mutation') {
    healthCache.clear();
    usageCache.clear();
    const nowIso = new Date().toISOString();
    bridgeState.lastInvalidatedAt = nowIso;
    notifyListeners({ type: 'invalidated', reason: String(reason || 'mutation'), at: nowIso });
    for (const hook of Array.from(invalidateHooks)) {
      try {
        hook(reason);
      } catch {
        // Best-effort cache invalidation toward coordinator.
      }
    }
  }

  function _bindChiefBridgeState(patchObj) {
    if (!patchObj || typeof patchObj !== 'object') return;
    for (const [k, v] of Object.entries(patchObj)) {
      if (Object.prototype.hasOwnProperty.call(bridgeState, k)) {
        bridgeState[k] = v;
      }
    }
  }

  function _notifyChiefInvalidate(fn) {
    if (typeof fn !== 'function') return () => {};
    invalidateHooks.add(fn);
    return () => invalidateHooks.delete(fn);
  }

  function _recordDiskWriteTimestamp(iso) {
    lastDiskWriteMs = Date.now();
    bridgeState.lastSummaryWriteAt = iso || new Date(lastDiskWriteMs).toISOString();
  }

  function _canThrottleDiskWrite() {
    return Date.now() - lastDiskWriteMs >= EVENT_WRITE_THROTTLE_MS;
  }

  return Object.freeze({
    apiVersion: GUARD_SERVICE_API_VERSION,
    version: PACKAGE_VERSION,
    activeProfile: defaultProfile,
    getHealthSummary,
    getUsageSummary,
    getRoutingSummary,
    getBaselineSummary,
    listChangePlans: listPlans,
    listEscalationTickets: listTickets,
    getSnapshot,
    formatBriefForCoordinator,
    subscribe,
    invalidate,
    getBridgeStatus,
    _bindChiefBridgeState,
    _notifyChiefInvalidate,
    _recordDiskWriteTimestamp,
    _canThrottleDiskWrite,
  });
}

export function attachChiefBridge({ ctx, guardService, activeProfile } = {}) {
  if (!ctx || typeof ctx.inject !== 'function' || !guardService) {
    return false;
  }

  const targetProfile = normalizeProfileTarget(activeProfile) || guardService.activeProfile || 'web';

  try {
    ctx.inject(['dshChief'], (chiefCtx) => {
      let chief = null;
      try {
        if (chiefCtx && typeof chiefCtx === 'object' && 'dshChief' in chiefCtx && chiefCtx.dshChief) {
          chief = chiefCtx.dshChief;
        }
      } catch {
        chief = null;
      }
      if (!chief && chiefCtx && typeof chiefCtx.get === 'function') {
        try {
          chief = chiefCtx.get('dshChief');
        } catch {
          chief = null;
        }
      }
      if (!chief || typeof chief !== 'object') return undefined;

      let satReg = null;
      let providerReg = null;
      let eventUnsub = null;
      let unbindInvalidate = null;

      try {
        if (typeof chief.registerSatellite === 'function') {
          satReg = chief.registerSatellite({
            id: GUARD_SATELLITE_ID,
            name: 'DSH Guard',
            version: PACKAGE_VERSION,
            description: 'Runtime health, context footprint, 24h usage telemetry, change plans & out-of-band tickets',
            capabilities: [
              'health-summary',
              'usage-telemetry',
              'routing-audit',
              'change-plans',
              'escalation-tickets',
            ],
            settingsSlot: 'chief.settings.extensions',
          });
        }
      } catch {
        satReg = null;
      }

      try {
        if (typeof chief.registerContextProvider === 'function') {
          providerReg = chief.registerContextProvider({
            id: GUARD_PIPE_A_PROVIDER_ID,
            satelliteId: GUARD_SATELLITE_ID,
            category: 'status',
            title: 'DSH Guard 运行态势',
            priority: 35,
            collect: () => {
              const text = guardService.formatBriefForCoordinator({ target: targetProfile, usageRange: '24h' });
              guardService._bindChiefBridgeState({ lastPipeACollectAt: new Date().toISOString() });
              return { text };
            },
          });
        }
      } catch {
        providerReg = null;
      }

      try {
        if (chief.chiefEvents && typeof chief.chiefEvents.subscribe === 'function') {
          eventUnsub = chief.chiefEvents.subscribe(
            ['chief:guard-blocked', 'chief:session-compact', 'chief:mission-switched'],
            (_payload, evt) => {
              const nowIso = new Date().toISOString();
              const evtType = (evt && evt.type) || 'chief:event';
              guardService._bindChiefBridgeState({
                lastEventType: evtType,
                lastEventAt: nowIso,
              });
              guardService.invalidate(evtType);
              if (guardService._canThrottleDiskWrite()) {
                try {
                  const res = writeHealthSummaryProjection(resolveDshHome(), { target: targetProfile, ctx });
                  if (res && res.ok) {
                    guardService._recordDiskWriteTimestamp(res.summary?.generatedAt || nowIso);
                  }
                } catch {
                  // Best-effort throttled disk projection sync.
                }
              }
            },
            { satelliteId: GUARD_SATELLITE_ID },
          );
        }
      } catch {
        eventUnsub = null;
      }

      try {
        if (typeof chief.invalidateExtContextCache === 'function') {
          unbindInvalidate = guardService._notifyChiefInvalidate(() => {
            try {
              chief.invalidateExtContextCache();
            } catch {
              // Ignore coordinator cache invalidation failure.
            }
          });
        }
      } catch {
        unbindInvalidate = null;
      }

      guardService._bindChiefBridgeState({
        connected: true,
        chiefApiVersion: String(chief.apiVersion || 'dsh-chief.extension/v1'),
        connectedAt: new Date().toISOString(),
      });

      const cleanup = () => {
        try {
          if (typeof providerReg === 'function') providerReg();
          else if (providerReg && typeof providerReg.unregister === 'function') providerReg.unregister();
        } catch {}
        try {
          if (typeof eventUnsub === 'function') eventUnsub();
        } catch {}
        try {
          if (typeof unbindInvalidate === 'function') unbindInvalidate();
        } catch {}
        try {
          if (typeof chief.unregisterSatellite === 'function') chief.unregisterSatellite(GUARD_SATELLITE_ID);
          else if (satReg && typeof satReg.unregister === 'function') satReg.unregister();
        } catch {}
        guardService._bindChiefBridgeState({
          connected: false,
          chiefApiVersion: '',
        });
      };

      try {
        if (chiefCtx && typeof chiefCtx.effect === 'function') {
          chiefCtx.effect(() => cleanup, 'dsh-guard: chief-bridge cleanup');
        } else if (typeof ctx.effect === 'function') {
          ctx.effect(() => cleanup, 'dsh-guard: chief-bridge cleanup');
        }
      } catch {
        // Ignore effect registration failure on minimal test mocks.
      }

      return cleanup;
    });
    return true;
  } catch {
    return false;
  }
}
