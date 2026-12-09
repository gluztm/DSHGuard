import { BoundaryDisclosure } from '../components/common.js'
import { ChevronIcon } from '../components/icons.js'
import { translatePinLabel, translateSnapshotReason } from '../i18n/index.js'
import { h } from '../react-runtime.js'
import { postAction } from '../runtime/api-core.js'
import { formatTimeShort } from '../runtime/formatters.js'
import { patch } from '../runtime/store.js'

export function renderSnapshotsTab(ctx) {
  const {
    state,
    t,
    data,
    snapshots,
    isWin,
    installerUrl,
    releaseUrl,
    activeProfile,
    auditLog,
  } = ctx
  return h(
  'div',
  { className: 'dshg-tab-body' },
  h(
    'div',
    { className: 'dshg-toolbar' },
    h(
      'button',
      {
        type: 'button',
        className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
        disabled: Boolean(state.busyKey),
        onClick: () =>
          postAction(
            '/snapshots/create',
            { target: activeProfile, reason: t.snapManualReason(activeProfile) },
            'snap-create',
            (res, copy) => copy.snapCreatedToast(res.snapshot.id),
          ),
      },
      state.busyKey === 'snap-create' ? t.snapCreating : t.snapCreateTargetBtn,
    ),
  ),

  h(
    'div',
    { className: 'dshg-card' },
    h(
      'div',
      { className: 'dshg-sec-head' },
      h('span', null, t.kpiSnaps),
      h('span', { className: 'dshg-badge', 'data-tone': 'muted' }, String(snapshots.total || 0)),
    ),
    snapshots.snapshots && snapshots.snapshots.length > 0
      ? h(
          'div',
          { className: 'dshg-list' },
          ...snapshots.snapshots.map((s) => {
            const expanded = Boolean(state.expandedSnaps[s.id])
            const trackColor = s.target === 'desktop' ? '#f59e0b' : s.target === 'all' ? '#10b981' : '#3b82f6'
            const fileStatusLabel = (st) =>
              st === 'same' ? t.fileSame : st === 'modified' ? t.fileModified : st === 'missing_now' ? t.fileMissing : t.fileUnknown
            const fileTone = (st) =>
              st === 'same' ? 'ok' : st === 'modified' || st === 'missing_now' ? 'warn' : 'muted'

            return h(
              'div',
              { key: s.id, className: 'dshg-item' },
              h(
                'div',
                { className: 'dshg-item-row' },
                h(
                  'div',
                  { className: 'dshg-item-main' },
                  h(
                    'div',
                    { className: 'dshg-item-title' },
                    h('span', { className: 'dshg-track-dot', style: { background: trackColor } }),
                    h('span', null, translateSnapshotReason(s.reason || s.id, state.lang)),
                    h('span', { className: 'dshg-pill' }, s.source === 'desktop' ? t.snapSourceDesktop : t.snapSourcePlugin),
                    s.pinned
                      ? h('span', { className: 'dshg-badge', 'data-tone': 'blue' }, translatePinLabel(s.pinLabel, state.lang) || t.snapPinnedBadge)
                      : null,
                  ),
                  h('div', { className: 'dshg-mono' }, `${s.target} · ${formatTimeShort(s.createdAt)} · ${t.filesUnit(s.itemCount)}`),
                ),
                h(
                  'span',
                  { className: 'dshg-badge', 'data-tone': s.changedCount > 0 ? 'warn' : 'ok' },
                  s.changedCount > 0 ? t.snapDiff(s.changedCount) : t.snapSame,
                ),
              ),
              h(
                'div',
                { className: 'dshg-actions', style: { justifyContent: 'space-between', marginTop: 2, flexWrap: 'wrap' } },
                h(
                  'div',
                  { className: 'dshg-actions' },
                  h(
                    'button',
                    {
                      type: 'button',
                      className: 'dshg-btn dshg-btn-sm',
                      onClick: () =>
                        patch({
                          expandedSnaps: { ...state.expandedSnaps, [s.id]: !expanded },
                        }),
                    },
                    t.snapFilesToggle((s.files || []).length),
                  ),
                  s.source !== 'desktop'
                    ? h(
                        'button',
                        {
                          type: 'button',
                          className: 'dshg-btn dshg-btn-sm',
                          disabled: Boolean(state.busyKey),
                          onClick: () =>
                            postAction(
                              '/snapshots/pin',
                              { snapshotId: s.id, pinned: !s.pinned, pinLabel: s.pinned ? '' : t.snapPinDefaultLabel },
                              `pin-${s.id}`,
                              (r, copy) => copy.snapPinnedToast(r.pinned),
                            ),
                        },
                        s.pinned ? t.snapUnpinBtn : t.snapPinBtn,
                      )
                    : null,
                ),
                s.restorableCount > 0
                  ? h(
                      'button',
                      {
                        type: 'button',
                        className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
                        disabled: Boolean(state.busyKey),
                        onClick: () =>
                          postAction(
                            '/snapshots/restore-config',
                            { snapshotId: s.id },
                            `restore-${s.id}`,
                            (res, copy) => copy.snapRestoredToast(res.restoredFiles.length, res.preRestoreId),
                          ),
                      },
                      state.busyKey === `restore-${s.id}` ? t.snapRestoring : t.snapRestoreBtn,
                    )
                  : h('span', { className: 'dshg-sec-sub' }, t.snapDesktopOnlyTip),
              ),
              expanded
                ? h(
                    'div',
                    { className: 'dshg-drawer' },
                    s.files && s.files.length > 0
                      ? s.files.map((f) =>
                          h(
                            'div',
                            { key: f.relPath || f.name, className: 'dshg-row' },
                            h('span', { className: 'dshg-mono' }, f.relPath || f.name),
                            h('span', { className: 'dshg-badge', 'data-tone': fileTone(f.status) }, fileStatusLabel(f.status)),
                          ),
                        )
                      : h('div', { className: 'dshg-sec-sub' }, t.snapNoFiles),
                  )
                : null,
            )
          }),
        )
      : h(
          'div',
          { className: 'dshg-empty' },
          h('div', { style: { fontWeight: 600, fontSize: 12 } }, t.snapshotsEmpty),
          h('div', { style: { fontSize: 11, lineHeight: 1.5 } }, t.snapshotsEmptyDesc),
        ),
  ),

  h(
    'details',
    { className: 'dshg-boundary' },
    h(
      'summary',
      null,
      h('span', null, t.auditSectionSummary(auditLog.length)),
      h(ChevronIcon, { size: 13 }),
    ),
    h(
      'div',
      { className: 'dshg-boundary-body' },
      auditLog.length > 0
        ? auditLog.map((entry, idx) =>
            h(
              'div',
              { key: `${entry.ts}-${idx}`, className: 'dshg-row' },
              h('span', { className: 'dshg-mono' }, `[${formatTimeShort(entry.ts)}] ${entry.action} · ${entry.target}`),
              h('span', { style: { fontSize: 10.5 } }, entry.summary),
            ),
          )
        : h('div', { className: 'dshg-sec-sub' }, t.auditEmpty),
    ),
  ),

  h(BoundaryDisclosure, {
    summary: t.boundarySnapsSummary,
    p1: t.boundarySnapsP1,
    p2: t.boundarySnapsP2,
    isWin,
    installerUrl,
    releaseUrl,
    t,
  }),
)
}
