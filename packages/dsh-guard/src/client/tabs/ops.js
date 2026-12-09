import { BoundaryDisclosure } from '../components/common.js'
import { h } from '../react-runtime.js'
import { renderOpsContractCard } from './ops-contract.js'
import { renderOpsGovernanceCards } from './ops-governance.js'
import { renderOpsHygieneCards } from './ops-hygiene.js'

export function renderOpsTab(ctx) {
  const { t, isWin, installerUrl, releaseUrl } = ctx
  return h(
    'div',
    { className: 'dshg-tab-body' },
    ...renderOpsHygieneCards(ctx),
    ...renderOpsGovernanceCards(ctx),
    renderOpsContractCard(ctx),
h(BoundaryDisclosure, {
  summary: t.boundaryOpsSummary,
  p1: t.boundaryOpsP1,
  p2: t.boundaryOpsP2,
  isWin,
  installerUrl,
  releaseUrl,
  t,
}),
  )
}
