import { createElement, type ComponentType } from 'react'
import { renderToString } from 'react-dom/server.browser'
import { isComponentName, isStatic, renderIsland } from '../server.ts'

/** Is around all that a file with 'use client' exports, on the server. */
export function island(value: any, file: string, name: string) {
  const isFunction = typeof value === 'function' && !value.prototype?.isReactComponent
  if (!isComponentName(name) || !(typeof value === 'function' || isWrapped(value))) return value

  const Island = (...args: [any]) => {
    if (!isStatic()) return isFunction ? value(...args) : createElement(value, args[0])

    const { attributes, html } = renderIsland(file, name, args[0], (props, id) =>
      renderToString(createElement(value as ComponentType<any>, props), { identifierPrefix: id }))
    return createElement('pageside-island', { ...attributes, style: { display: 'contents' }, dangerouslySetInnerHTML: { __html: html } })
  }
  return typeof value === 'function' ? Object.assign(Island, value) : Island
}

/** Whether it is what memo, forwardRef and lazy return. A context is an object too, but has to be the same one everywhere. */
const isWrapped = (value: any) =>
  ['react.memo', 'react.forward_ref', 'react.lazy'].some(kind => value?.$$typeof === Symbol.for(kind))
