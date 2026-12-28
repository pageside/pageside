import { createElement, type ComponentType } from 'preact'
import { renderToString } from 'preact-render-to-string'
import { isComponentName, isStatic, renderIsland } from '../server.ts'
import { withIds } from './ids.ts'

/** Is around all that a file with 'use client' exports, on the server. */
export function island(value: any, file: string, name: string) {
  if (!isComponentName(name) || typeof value !== 'function') return value

  const Island = (given: any) => {
    if (!isStatic()) return createElement(value, given)

    const { attributes, html } = renderIsland(file, name, given, (props, id) =>
      renderToString(withIds(id, createElement(value as ComponentType<any>, props))))
    return createElement('pageside-island', { ...attributes, style: { display: 'contents' }, dangerouslySetInnerHTML: { __html: html } })
  }
  return Object.assign(Island, value)
}
