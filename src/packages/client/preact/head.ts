import { createElement, options, type ComponentType, type VNode } from 'preact'

// React puts <title>, <meta> and <link> from any component in the head. Preact leaves them where they are, so here a component
// takes their place.

export interface HeadProps {
  type: string
  /** What the element was given. */
  props: Record<string, any>
}

/** Elements in an image can have a title too, and that one is a part of the image. */
const svg = /^(svg|g|symbol|use|image|path|rect|circle|ellipse|line|polyline|polygon|text|tspan)$/

let component: ComponentType<HeadProps>
let isElement = false

/** Chooses what takes their place. Preact tells about every element when it is made. */
export function replaceHeadElements(replacement: ComponentType<HeadProps>) {
  component = replacement
  const next = options.vnode
  options.vnode = vnode => {
    if (!isElement && isForHead(vnode)) {
      Object.assign(vnode, { type: component, props: { type: vnode.type, props: vnode.props } })
    } else if (typeof vnode.type === 'string' && svg.test(vnode.type)) {
      for (const child of [vnode.props.children].flat() as VNode<any>[]) {
        if (child?.type === component && child.props.type === 'title') {
          Object.assign(child, child.props)
          next?.(child)
        }
      }
    }
    next?.(vnode)
  }
}

/** The element as it was written. */
export function elementOf({ type, props }: HeadProps) {
  isElement = true
  try {
    return createElement(type, props)
  } finally {
    isElement = false
  }
}

const isForHead = ({ type, props }: VNode<any>) =>
  !props.itemprop && !props.itemProp && (type === 'title' || type === 'meta' || type === 'link' && props.rel !== 'stylesheet')
