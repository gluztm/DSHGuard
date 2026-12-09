import { h } from '../react-runtime.js'
import { runUsageCalc, saveUsagePricingPatch } from '../runtime/api-usage.js'
import { formatMoney } from '../runtime/formatters.js'
import { patch } from '../runtime/store.js'

export function renderUsagePricing(ctx) {
  const { state, t, pCfg, curCode, providers } = ctx
  return h(
    'div',
    { className: 'dshg-tab-body' },
    h(
      'div',
      { className: 'dshg-card' },
      h('div', { className: 'dshg-sec-head' }, h('span', null, t.usagePricingRulesTitle)),
      h(
        'div',
        { className: 'dshg-calc-grid' },
        h(
          'div',
          { style: { display: 'flex', flexDirection: 'column', gap: 4 } },
          h('span', { className: 'dshg-sec-sub' }, t.usageFxRateLabel),
          h('input', {
            className: 'dshg-input',
            value: state.usageFxDraft,
            onChange: (e) => patch({ usageFxDraft: e.target.value }),
          }),
        ),
        h(
          'div',
          { style: { display: 'flex', flexDirection: 'column', gap: 4 } },
          h('span', { className: 'dshg-sec-sub' }, t.usageCurrencyLabel),
          h(
            'div',
            { className: 'dshg-seg-2' },
            ...[
              ['USD', 'USD ($)'],
              ['CNY', 'CNY (¥)'],
            ].map(([cc, cl]) =>
              h(
                'button',
                {
                  key: cc,
                  type: 'button',
                  className: 'dshg-seg-btn',
                  'data-active': curCode === cc ? 'true' : 'false',
                  onClick: () => saveUsagePricingPatch({ currency: cc }),
                },
                cl,
              ),
            ),
          ),
        ),
      ),
      h(
        'label',
        { className: 'dshg-row', style: { justifyContent: 'flex-start', cursor: 'pointer' } },
        h('input', {
          type: 'checkbox',
          checked: pCfg.peakPricingEnabled !== false,
          onChange: (e) => saveUsagePricingPatch({ peakPricingEnabled: e.target.checked }),
        }),
        h('span', null, t.usagePeakLabel),
      ),
      h(
        'label',
        { className: 'dshg-row', style: { justifyContent: 'flex-start', cursor: 'pointer' } },
        h('input', {
          type: 'checkbox',
          checked: pCfg.useOfficialCny !== false,
          onChange: (e) => saveUsagePricingPatch({ useOfficialCny: e.target.checked }),
        }),
        h('span', null, t.usageOfficialCnyLabel),
      ),
      h(
        'div',
        { className: 'dshg-actions' },
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
            disabled: Boolean(state.busyKey),
            onClick: () => saveUsagePricingPatch({ usdToCnyRate: Number(state.usageFxDraft) || 7.2 }),
          },
          t.usageSavePricingBtn,
        ),
      ),
    ),

    h(
      'div',
      { className: 'dshg-card' },
      h('div', { className: 'dshg-sec-head' }, h('span', null, t.usageMultipliersTitle)),
      h('div', { className: 'dshg-sec-sub' }, t.usageMultAddHint),
      h(
        'div',
        { className: 'dshg-toolbar', style: { alignItems: 'flex-end' } },
        h(
          'div',
          { className: 'dshg-field', style: { flex: '1 1 130px' } },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblProvider),
          h('input', {
            className: 'dshg-input',
            placeholder: 'deepseek-official / qwen / ...',
            value: state.usageMultProvDraft,
            onChange: (e) => patch({ usageMultProvDraft: e.target.value }),
          }),
        ),
        h(
          'div',
          { className: 'dshg-field', style: { width: 84 } },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblMult),
          h('input', {
            className: 'dshg-input',
            placeholder: '1.0',
            value: state.usageMultValDraft,
            onChange: (e) => patch({ usageMultValDraft: e.target.value }),
          }),
        ),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            style: { height: 29 },
            disabled: Boolean(state.busyKey),
            onClick: () => {
              const pKey = String(state.usageMultProvDraft || '').trim().toLowerCase()
              if (!pKey) return
              const nextMults = { ...(pCfg.providerMultipliers || {}) }
              nextMults[pKey] = Math.max(0, Number(state.usageMultValDraft) || 0)
              saveUsagePricingPatch({ providerMultipliers: nextMults })
            },
          },
          t.usageAddMultBtn,
        ),
      ),
      Object.keys(pCfg.providerMultipliers || {}).length > 0
        ? h(
            'div',
            { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
            ...Object.entries(pCfg.providerMultipliers || {}).map(([pk, pv]) =>
              h(
                'button',
                {
                  key: pk,
                  type: 'button',
                  className: 'dshg-pill',
                  title: 'Click to remove multiplier',
                  onClick: () => {
                    const nextMults = { ...(pCfg.providerMultipliers || {}) }
                    delete nextMults[pk]
                    saveUsagePricingPatch({ providerMultipliers: nextMults })
                  },
                },
                `${pk}: ×${pv} ×`,
              ),
            ),
          )
        : null,
      h('div', { className: 'dshg-sec-sub', style: { marginTop: 4 } }, t.usageOverrideTitle),
      h(
        'div',
        { className: 'dshg-calc-grid' },
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblModel),
          h('input', {
            className: 'dshg-input',
            placeholder: t.usageModelPh,
            value: state.usageOvKeyDraft,
            onChange: (e) => patch({ usageOvKeyDraft: e.target.value }),
          }),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblCurrency),
          h(
            'select',
            {
              className: 'dshg-select',
              value: state.usageOvCurDraft,
              onChange: (e) => patch({ usageOvCurDraft: e.target.value }),
            },
            h('option', { value: 'USD' }, 'USD / 1M'),
            h('option', { value: 'CNY' }, 'CNY / 1M'),
          ),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblInRate),
          h('input', { className: 'dshg-input', placeholder: '0', value: state.usageOvInDraft, onChange: (e) => patch({ usageOvInDraft: e.target.value }) }),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblOutRate),
          h('input', { className: 'dshg-input', placeholder: '0', value: state.usageOvOutDraft, onChange: (e) => patch({ usageOvOutDraft: e.target.value }) }),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblCrRate),
          h('input', { className: 'dshg-input', placeholder: '0', value: state.usageOvCrDraft, onChange: (e) => patch({ usageOvCrDraft: e.target.value }) }),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblCwRate),
          h('input', { className: 'dshg-input', placeholder: '0', value: state.usageOvCwDraft, onChange: (e) => patch({ usageOvCwDraft: e.target.value }) }),
        ),
      ),
      h(
        'div',
        { className: 'dshg-toolbar' },
        h(
          'label',
          { className: 'dshg-row', style: { justifyContent: 'flex-start', cursor: 'pointer' } },
          h('input', {
            type: 'checkbox',
            checked: Boolean(state.usageOvFreeDraft),
            onChange: (e) => patch({ usageOvFreeDraft: e.target.checked }),
          }),
          h('span', null, t.usageFreeLocalChk),
        ),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-sm',
            disabled: Boolean(state.busyKey),
            onClick: () => {
              const key = String(state.usageOvKeyDraft || '').trim()
              if (!key) return
              const nextOv = { ...(pCfg.modelOverrides || {}) }
              nextOv[key] = {
                input: Number(state.usageOvInDraft) || 0,
                output: Number(state.usageOvOutDraft) || 0,
                cacheRead: Number(state.usageOvCrDraft) || 0,
                cacheWrite: Number(state.usageOvCwDraft) || 0,
                currency: state.usageOvCurDraft || 'USD',
                freeLocal: Boolean(state.usageOvFreeDraft),
              }
              saveUsagePricingPatch({ modelOverrides: nextOv })
            },
          },
          t.usageSaveOverrideBtn,
        ),
      ),
      Object.keys(pCfg.modelOverrides || {}).length > 0
        ? h(
            'div',
            { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
            ...Object.entries(pCfg.modelOverrides || {}).map(([ok, ovRule]) =>
              h(
                'button',
                {
                  key: ok,
                  type: 'button',
                  className: 'dshg-pill',
                  onClick: () => {
                    const nextOv = { ...(pCfg.modelOverrides || {}) }
                    delete nextOv[ok]
                    saveUsagePricingPatch({ modelOverrides: nextOv })
                  },
                },
                ovRule.freeLocal ? `${ok}: $0 本地 ×` : `${ok}: ${ovRule.currency === 'CNY' ? '¥' : '$'}${ovRule.input}/${ovRule.output} ×`,
              ),
            ),
          )
        : null,
    ),

    h(
      'div',
      { className: 'dshg-card' },
      h('div', { className: 'dshg-sec-head' }, h('span', null, t.usageCalcTitle)),
      h(
        'div',
        { className: 'dshg-calc-grid' },
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblCalcModel),
          h(
            'select',
            {
              className: 'dshg-select',
              value: state.usageCalcModel,
              onChange: (e) => {
                const mid = e.target.value
                const found = (state.usagePricingCatalog || []).find((x) => x.id === mid)
                const prov = found ? found.provider : state.usageCalcProvider
                patch({ usageCalcModel: mid, usageCalcProvider: prov })
                runUsageCalc({ model: mid, provider: prov })
              },
            },
            ...(state.usagePricingCatalog.length > 0
              ? state.usagePricingCatalog
              : [{ id: 'deepseek-v4.1-flash', provider: 'deepseek' }, { id: 'deepseek-v4-pro', provider: 'deepseek' }, { id: 'claude-sonnet-4-5', provider: 'anthropic' }, { id: 'gemini-4-hydrogen', provider: 'google' }]
            ).map((c) => h('option', { key: c.id, value: c.id }, `${c.id} (${c.provider})`)),
          ),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblPeakSlot),
          h(
            'select',
            {
              className: 'dshg-select',
              value: state.usageCalcPeakMode,
              onChange: (e) => {
                patch({ usageCalcPeakMode: e.target.value })
                runUsageCalc({ peakMode: e.target.value })
              },
            },
            h('option', { value: 'auto' }, t.usageCalcPeakAuto),
            h('option', { value: 'offPeak' }, t.usageCalcPeakOff),
            h('option', { value: 'peak' }, t.usageCalcPeakOn),
          ),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblInTok),
          h('input', { className: 'dshg-input', placeholder: '0', value: state.usageCalcIn, onChange: (e) => patch({ usageCalcIn: e.target.value }) }),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblOutTok),
          h('input', { className: 'dshg-input', placeholder: '0', value: state.usageCalcOut, onChange: (e) => patch({ usageCalcOut: e.target.value }) }),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblCrTok),
          h('input', { className: 'dshg-input', placeholder: '0', value: state.usageCalcCr, onChange: (e) => patch({ usageCalcCr: e.target.value }) }),
        ),
        h(
          'div',
          { className: 'dshg-field' },
          h('label', { className: 'dshg-field-lbl' }, t.usageLblMult),
          h('input', { className: 'dshg-input', placeholder: '1.0', value: state.usageCalcMult, onChange: (e) => patch({ usageCalcMult: e.target.value }) }),
        ),
      ),
      h(
        'div',
        { className: 'dshg-actions', style: { flexWrap: 'wrap' } },
        ...[
          ['10K / 2K / 50K', '10000', '2000', '50000'],
          ['100K / 10K / 500K', '100000', '10000', '500000'],
          ['1M / 100K / 0', '1000000', '100000', '0'],
        ].map(([lbl, pIn, pOut, pCr]) =>
          h(
            'button',
            {
              key: lbl,
              type: 'button',
              className: 'dshg-btn dshg-btn-sm',
              onClick: () => {
                patch({ usageCalcIn: pIn, usageCalcOut: pOut, usageCalcCr: pCr })
                runUsageCalc({ input: pIn, output: pOut, cacheRead: pCr })
              },
            },
            lbl,
          ),
        ),
        h(
          'button',
          {
            type: 'button',
            className: 'dshg-btn dshg-btn-primary dshg-btn-sm',
            onClick: () => runUsageCalc(),
          },
          t.usageCalcBtn,
        ),
      ),
      state.usageCalcResult
        ? h(
            'div',
            { className: 'dshg-req-detail' },
            h(
              'div',
              { className: 'dshg-row' },
              h('strong', null, `$${Number(state.usageCalcResult.costUsd || 0).toFixed(4)}  /  ¥${Number(state.usageCalcResult.costCny || 0).toFixed(4)}`),
              h('span', { className: 'dshg-pill' }, `${state.usageCalcResult.tierLabel} · ×${state.usageCalcResult.multiplier}`),
            ),
            h(
              'div',
              { className: 'dshg-sec-sub' },
              `输入 ${formatMoney(state.usageCalcResult.inputCost, 5, state.usageCalcResult.currencySymbol)} + 输出 ${formatMoney(state.usageCalcResult.outputCost, 5, state.usageCalcResult.currencySymbol)} + 缓存命中 ${formatMoney(state.usageCalcResult.cacheReadCost, 5, state.usageCalcResult.currencySymbol)} + 缓存写 ${formatMoney(state.usageCalcResult.cacheWriteCost, 5, state.usageCalcResult.currencySymbol)} · 缓存省下 ${formatMoney(state.usageCalcResult.cacheSavedDisplay, 4, state.usageCalcResult.currencySymbol)}`,
            ),
          )
        : null,
    ),
  )
}
