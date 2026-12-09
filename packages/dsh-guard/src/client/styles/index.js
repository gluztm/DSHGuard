import { STYLE_ID } from '../constants.js'
import { CSS_BASE } from './base.js'
import { CSS_USAGE } from './usage.js'

export const CSS = CSS_BASE + '\n' + CSS_USAGE

export function ensureStyles() {
  if (typeof document === 'undefined' || !document.head) return
  if (document.getElementById(STYLE_ID)) return
  const el = document.createElement('style')
  el.id = STYLE_ID
  el.textContent = CSS
  document.head.appendChild(el)
}
