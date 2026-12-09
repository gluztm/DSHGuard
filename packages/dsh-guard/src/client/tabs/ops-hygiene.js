import { translateBucketLabel, translateDiffSummary, translateLogSuggestion, translateSafetyLevel, translateSectionName, translateSeverity } from '../i18n/index.js'
import { h } from '../react-runtime.js'
import { executeRecycle, fetchLogRadar, fetchProfileDiff, previewStoragePlan, restoreRecycle, syncDiffSections } from '../runtime/api-ops.js'
import { formatTimeShort } from '../runtime/formatters.js'
import { patch } from '../runtime/store.js'

export function renderOpsHygieneCards(ctx) {
  const { state, t, data, activeProfile, syncSource, syncTarget } = ctx
  const logsData = state.logsData || {
    hoursWindow: state.logHours || 168,
    scannedFiles: 0,
    humanScannedSize: '0 B',
    errorCount: 0,
    warnCount: 0,
    uniqueCount: 0,
    signatures: [],
  }
  const storageData = state.storageData || {
    totalBytes: 0,
    humanTotalSize: '0 B',
    humanSafeReclaimableSize: '0 B',
    skippedSensitiveCount: 0,
    buckets: [],
    recycleBatches: [],
  }
  const maxBucketBytes = Math.max(
    1,
    ...(storageData.buckets || []).map((b) => Number(b.totalBytes) || 0),
  )
  const selectedSectionList = Object.keys(state.syncSections).filter((k) => state.syncSections[k])
  const hasDiffSyncables =
    state.diffData &&
    (state.diffData.sections || []).some(
      (s) => selectedSectionList.includes(s.section) && s.syncableCount > 0,
    )

  return [
  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, t.opsLogsTitle),
      h(
        'div',
        { className: 'dshg-actions' },
        ...[24, 72, 168].map((hrs) =>
          h(
            'button',
            {
              key: hrs,
              type: 'button',
              className: 'dshg-btn dshg-btn-sm',
              disabled: Boolean(state.busyKey),
              style:
                state.logHours === hrs
                  ? { borderColor: 'var(--dshg-accent-border)', background: 'var(--dshg-accent-soft)' }
                  : undefined,
              onClick: () => fetchLogRadar(hrs),
            },
            hrs === 168 ? '7d' : `${hrs}h`,
          ),
        ),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            disabled: Boolean(state.busyKey),
            onClick: () => fetchLogRadar(state.logHours),
          },
          t.opsLogsScanBtn,
        ),
      ),
    ),
    h('div', { className: 'dshg-sec-sub' }, t.opsLogsSub),
    h(
      'div',
      { className: 'dshg-pills' },
      h(
        'span',
        {
          className: 'dshg-badge',
          'data-tone': logsData.errorCount > 0 ? 'warn' : 'ok',
        },
        t.opsLogsSummary(
          logsData.scannedFiles || 0,
          logsData.humanScannedSize || '0 B',
          logsData.errorCount || 0,
          logsData.warnCount || 0,
          logsData.uniqueCount || 0,
        ),
      ),
    ),
    (logsData.signatures || []).length > 0
      ? h(
          'div',
          { className: 'dshg-list' },
          ...logsData.signatures.slice(0, 12).map((sig) =>
            h(
              'div',
              { key: sig.signature, className: 'dshg-item' },
              h(
                'div',
                { className: 'dshg-item-title' },
                h(
                  'span',
                  { className: 'dshg-badge', 'data-tone': sig.severity === 'error' ? 'warn' : 'blue' },
                  `${translateSeverity(sig.severity, t)} ×${sig.count}`,
                ),
                h('span', { className: 'dshg-pill' }, sig.component || 'dsh'),
                sig.lastSeen ? h('span', { className: 'dshg-mono' }, formatTimeShort(sig.lastSeen)) : null,
              ),
              h('div', { className: 'dshg-mono' }, sig.sample),
              sig.suggestion ? h('div', { className: 'dshg-sec-sub' }, translateLogSuggestion(sig.suggestion, state.lang)) : null,
            ),
          ),
        )
      : h('div', { className: 'dshg-sec-sub' }, t.opsLogsEmpty),
  ),

  // 2. Storage Heatmap & Reversible Recycle
  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, `${t.opsStorageTitle} (${storageData.humanTotalSize})`),
      h(
        'span',
        { className: 'dshg-badge', 'data-tone': 'ok' },
        storageData.humanSafeReclaimableSize || '0 B',
      ),
    ),
    h('div', { className: 'dshg-sec-sub' }, t.opsStorageSub),
    (storageData.buckets || []).length > 0
      ? h(
          'div',
          { className: 'dshg-list' },
          ...storageData.buckets.map((b) => {
            const pct = b.totalBytes > 0 ? Math.max(4, Math.round((b.totalBytes / maxBucketBytes) * 100)) : 0
            const checked = Boolean(state.selectedBuckets[b.id])
            return h(
              'div',
              { key: b.id, className: 'dshg-item' },
              h(
                'div',
                { className: 'dshg-row' },
                h(
                  'label',
                  { className: 'dshg-chk-label' },
                  h('input', {
                    type: 'checkbox',
                    disabled: !b.canRecycle,
                    checked: b.canRecycle && checked,
                    onChange: (e) =>
                      patch({
                        selectedBuckets: { ...state.selectedBuckets, [b.id]: Boolean(e.target.checked) },
                        storagePlan: null,
                      }),
                  }),
                  h('span', { style: { fontWeight: 600, color: 'var(--dshg-text)' } }, translateBucketLabel(b, state.lang)),
                  h(
                    'span',
                    {
                      className: 'dshg-badge',
                      'data-tone': b.safetyLevel === 'safe' ? 'ok' : b.safetyLevel === 'protected' ? 'muted' : 'blue',
                    },
                    translateSafetyLevel(b.safetyLevel, t),
                  ),
                ),
                h('span', { className: 'dshg-mono dshg-nowrap' }, `${b.humanSize} (${b.fileCount})`),
              ),
              h(
                'div',
                { className: 'dshg-bar-track' },
                h('div', {
                  className: 'dshg-bar-fill',
                  'data-tone': b.safetyLevel,
                  style: { width: `${pct}%` },
                }),
              ),
            )
          }),
        )
      : null,
    h(
      'div',
      { className: 'dshg-toolbar' },
      h(
        'select',
        {
          className: 'dshg-select',
          value: String(state.storageMinAge || 0),
          onChange: (e) => patch({ storageMinAge: Number(e.target.value) || 0, storagePlan: null }),
        },
        h('option', { value: '0' }, t.opsStorageAgeAll),
        h('option', { value: '7' }, t.opsStorageAge7),
        h('option', { value: '30' }, t.opsStorageAge30),
      ),
      h(
        'div',
        { className: 'dshg-actions' },
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            disabled: Boolean(state.busyKey),
            onClick: previewStoragePlan,
          },
          t.opsStorageDryRunBtn,
        ),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
            disabled: Boolean(state.busyKey),
            onClick: executeRecycle,
          },
          t.opsStorageRecycleBtn,
        ),
      ),
    ),
    state.storagePlan
      ? h(
          'div',
          { className: 'dshg-preview-box' },
          h(
            'div',
            { className: 'dshg-row' },
            h(
              'strong',
              { style: { fontSize: 11.5 } },
              t.storageDryRunSummary(
                state.storagePlan.itemCount,
                state.storagePlan.humanTotalSize,
                state.storagePlan.skippedSensitiveCount,
              ),
            ),
          ),
          ...(state.storagePlan.items || []).slice(0, 6).map((it) =>
            h('div', { key: it.relPath, className: 'dshg-mono' }, `[${it.bucket}] ${it.relPath} (${it.size} B)`),
          ),
        )
      : null,
    (storageData.recycleBatches || []).length > 0
      ? h(
          'div',
          { className: 'dshg-drawer' },
          h('div', { style: { fontSize: 11.5, fontWeight: 600 } }, t.opsStorageBatchesTitle),
          ...storageData.recycleBatches.slice(0, 5).map((batch) =>
            h(
              'div',
              { key: batch.id, className: 'dshg-row' },
              h('span', { className: 'dshg-mono' }, `${batch.id} · ${batch.itemCount} 项`),
              batch.restoredAt
                ? h('span', { className: 'dshg-badge', 'data-tone': 'ok' }, t.opsStorageRestoredTag)
                : h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      disabled: Boolean(state.busyKey),
                      onClick: () => restoreRecycle(batch.id),
                    },
                    t.opsStorageRestoreBtn,
                  ),
            ),
          ),
        )
      : null,
  ),

  // 3. Explicit On-Demand web <-> desktop Diff & Merge
  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, t.opsSyncTitle),
      h('span', { className: 'dshg-pill' }, `${syncSource} -> ${syncTarget}`),
    ),
    h('div', { className: 'dshg-sec-sub' }, t.opsSyncSub),
    h(
      'div',
      { className: 'dshg-toolbar' },
      h(
        'div',
        { className: 'dshg-actions' },
        ...['llm-providers', 'mcp-servers', 'permissions'].map((sec) =>
          h(
            'label',
            { key: sec, className: 'dshg-chk-label' },
            h('input', {
              type: 'checkbox',
              checked: Boolean(state.syncSections[sec]),
              onChange: (e) =>
                patch({ syncSections: { ...state.syncSections, [sec]: Boolean(e.target.checked) } }),
            }),
            h('span', null, translateSectionName(sec, t)),
          ),
        ),
      ),
      h(
        'div',
        { className: 'dshg-actions' },
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            disabled: Boolean(state.busyKey),
            onClick: () => patch({ syncSource: syncTarget, syncTarget: syncSource, diffData: null }),
          },
          t.opsSyncSwapBtn,
        ),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            disabled: Boolean(state.busyKey),
            onClick: () => fetchProfileDiff(syncSource, syncTarget),
          },
          t.opsSyncCompareBtn,
        ),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm dshg-btn-primary',
            disabled: Boolean(state.busyKey || !hasDiffSyncables || selectedSectionList.length === 0),
            onClick: () => syncDiffSections(syncSource, syncTarget),
          },
          t.opsSyncMergeBtn,
        ),
      ),
    ),
    state.diffData
      ? state.diffData.inSync
        ? h('div', { className: 'dshg-sec-sub' }, t.opsSyncInSync)
        : h(
            'div',
            { className: 'dshg-list' },
            ...(state.diffData.sections || []).map((sec) =>
              h(
                'div',
                { key: sec.section, className: 'dshg-item' },
                h(
                  'div',
                  { className: 'dshg-row' },
                  h('strong', { style: { fontSize: 11.5 } }, translateSectionName(sec.section, t)),
                  h(
                    'span',
                    { className: 'dshg-badge', 'data-tone': sec.diffCount > 0 ? 'warn' : 'ok' },
                    t.diffSectionSummary(sec.sourceCount, sec.targetCount, sec.diffCount),
                  ),
                ),
                ...sec.items
                  .filter((i) => i.status !== 'equal')
                  .slice(0, 6)
                  .map((i) =>
                    h(
                      'div',
                      { key: i.key, className: 'dshg-mono' },
                      `[${i.status}] ${i.key}: ${translateDiffSummary(i.sourceSummary || i.targetSummary || '', state.lang)}`,
                    ),
                  ),
              ),
            ),
          )
      : h('div', { className: 'dshg-sec-sub' }, t.opsSyncEmptyHint),
  ),
  ]
}
