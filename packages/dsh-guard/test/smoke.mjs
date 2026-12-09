import { createSmokeFixture } from './lib/fixture.mjs'
import { runCoreSmoke } from './smoke-core.mjs'
import { runGovernanceSmoke } from './smoke-governance.mjs'
import { runRoutingBaselineSmoke } from './smoke-routing-baseline.mjs'
import { runHttpToolsSmoke } from './smoke-http-tools.mjs'
import { runCliSmoke } from './smoke-cli.mjs'

const fx = await createSmokeFixture()
try {
  await runCoreSmoke(fx)
  await runGovernanceSmoke(fx)
  await runRoutingBaselineSmoke(fx)
  await runHttpToolsSmoke(fx)
  await runCliSmoke(fx)
  console.log('dsh-guard v2.8.0 smoke test PASSED (single-track + DSH-only request logs + pricing calculator + routing + baseline + blueprint + Phase 4 governance contract + 42 HTTP routes + 17 tools + CLI checks)')
} finally {
  await fx.cleanup()
}
