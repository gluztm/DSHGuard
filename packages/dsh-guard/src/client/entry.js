import { ChiefGuardExtensionCard, createGuardUiBus } from './chief-slot.js'
import { GuardIcon } from './components/icons.js'
import { SIDE_ID } from './constants.js'
import { COPY } from './i18n/index.js'
import { MainGuardPage, SidebarGuardTab } from './panel.js'
import { store } from './runtime/store.js'

export function createClientPlugin() {
  return {
    inject: ['slots', 'sidebarRightTabs'],
    apply(ctx) {
      try {
        if (ctx && typeof ctx.provide === 'function') {
          ctx.provide('dshGuardUi', createGuardUiBus())
        }
      } catch {
        // Ignore if client runtime does not support ctx.provide.
      }

      if (ctx && typeof ctx.effect === 'function') {
        ctx.effect(() => {
          const tabs = typeof ctx.get === 'function' ? ctx.get('sidebarRightTabs') : ctx.sidebarRightTabs
          if (!tabs || typeof tabs.register !== 'function') return undefined
          const cur = typeof tabs.get === 'function' ? tabs.get(SIDE_ID) : null
          if (cur && cur.id === SIDE_ID) return undefined
          try {
            return tabs.register({
              id: SIDE_ID,
              kind: SIDE_ID,
              priority: 'extension',
              title: () => (COPY[store.lang] || COPY.zh).brand,
              guide: [
                {
                  id: SIDE_ID,
                  order: 60,
                  title: () => (COPY[store.lang] || COPY.zh).brand,
                  description: () => (COPY[store.lang] || COPY.zh).guideDesc,
                  icon: GuardIcon,
                },
              ],
            })
          } catch (err) {
            if (/already registered/i.test(String((err && err.message) || err))) {
              return undefined
            }
            throw err
          }
        }, 'dsh-guard: right-sidebar tab')

        if (ctx.slots && typeof ctx.slots.inject === 'function' && typeof ctx.slots.register === 'function') {
          ctx.slots.inject('sidebar.right.pane.tab', () =>
            ctx.slots.register({ name: 'sidebar.right.pane.tab', key: SIDE_ID, order: 120 }, SidebarGuardTab),
          )
          ctx.slots.inject('sidebar.panellist', () =>
            ctx.slots.register(
              { name: 'sidebar.panellist', id: SIDE_ID, order: 55, label: () => (COPY[store.lang] || COPY.zh).brand },
              GuardIcon,
            ),
          )
          ctx.slots.inject('main', () =>
            ctx.slots.register({ name: 'main', key: SIDE_ID, locale: 'zh-CN' }, MainGuardPage),
          )
          ctx.slots.inject('chief.settings.extensions', () =>
            ctx.slots.register(
              { name: 'chief.settings.extensions', key: 'dsh-guard-bridge', order: 20 },
              ChiefGuardExtensionCard,
            ),
          )
        }
      }
    },
  }
}
