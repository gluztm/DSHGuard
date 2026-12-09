import { ChevronIcon } from './icons.js'
import { React, h } from '../react-runtime.js'

export class GuardErrorBoundary extends React.Component {
  constructor(props) {
    super(props)
    this.state = { error: null }
  }
  static getDerivedStateFromError(error) {
    return { error }
  }
  render() {
    if (this.state.error) {
      return h(
        'div',
        { className: 'dshg-wrap' },
        h(
          'div',
          { className: 'dshg-error' },
          `DSH Companion Error: ${String(this.state.error.message || this.state.error)}`,
        ),
      )
    }
    return this.props.children
  }
}

export function BoundaryDisclosure(props) {
  const { summary, p1, p2, isWin, installerUrl, releaseUrl, t } = props
  return h(
    'details',
    { className: 'dshg-boundary' },
    h(
      'summary',
      null,
      h('span', null, summary),
      h(ChevronIcon, { size: 13 }),
    ),
    h(
      'div',
      { className: 'dshg-boundary-body' },
      h('div', null, p1),
      h('div', null, p2),
      isWin
        ? h(
            'div',
            { className: 'dshg-boundary-links' },
            h(
              'a',
              { href: installerUrl, target: '_blank', rel: 'noopener noreferrer' },
              t.desktopWinLink,
            ),
            h(
              'a',
              { href: releaseUrl, target: '_blank', rel: 'noopener noreferrer' },
              t.desktopReleaseLink,
            ),
          )
        : h('div', { style: { opacity: 0.85 } }, t.desktopNonWinNote),
    ),
  )
}

export function ToggleSwitch(props) {
  const { on, disabled, busy, onToggle, title } = props
  return h(
    'button',
    {
      type: 'button',
      role: 'switch',
      'aria-checked': Boolean(on),
      'aria-label': title,
      className: 'dshg-switch',
      'data-on': Boolean(on) ? 'true' : 'false',
      disabled: Boolean(disabled || busy),
      onClick: onToggle,
    },
    h('span', { className: 'dshg-switch-thumb' }),
  )
}
