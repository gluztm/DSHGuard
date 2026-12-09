import { h } from '../react-runtime.js'

export function SvgIcon(props) {
  const size = props.size || 15
  return h(
    'svg',
    {
      width: size,
      height: size,
      viewBox: '0 0 24 24',
      fill: 'none',
      stroke: 'currentColor',
      strokeWidth: 2,
      strokeLinecap: 'round',
      strokeLinejoin: 'round',
      className: props.className || undefined,
      'aria-hidden': 'true',
    },
    props.children,
  )
}

export function GuardIcon(props) {
  return h(
    SvgIcon,
    props,
    h('path', { d: 'M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z' }),
    h('path', { d: 'm9 12 2 2 4-4' }),
  )
}

export function RefreshIcon(props) {
  return h(
    SvgIcon,
    props,
    h('path', { d: 'M21 12a9 9 0 0 0-9-9 9.75 9.75 0 0 0-6.74 2.74L3 8' }),
    h('path', { d: 'M3 3v5h5' }),
    h('path', { d: 'M3 12a9 9 0 0 0 9 9 9.75 9.75 0 0 0 6.74-2.74L21 16' }),
    h('path', { d: 'M16 16h5v5' }),
  )
}

export function SearchIcon(props) {
  return h(
    SvgIcon,
    props,
    h('circle', { cx: 11, cy: 11, r: 7 }),
    h('path', { d: 'm20 20-3.5-3.5' }),
  )
}

export function ChevronIcon(props) {
  return h(
    SvgIcon,
    { size: props.size || 13 },
    h('path', { d: 'm6 9 6 6 6-6' }),
  )
}

export function ExternalIcon(props) {
  return h(
    SvgIcon,
    props,
    h('path', { d: 'M15 3h6v6' }),
    h('path', { d: 'M10 14 21 3' }),
    h('path', { d: 'M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6' }),
  )
}

export function CheckCircleIcon(props) {
  return h(
    SvgIcon,
    props,
    h('circle', { cx: 12, cy: 12, r: 9 }),
    h('path', { d: 'm9 12 2 2 4-4' }),
  )
}

export function LockIcon(props) {
  return h(
    SvgIcon,
    props,
    h('rect', { x: 4, y: 11, width: 16, height: 10, rx: 2 }),
    h('path', { d: 'M7 11V7a5 5 0 0 1 10 0v4' }),
  )
}
