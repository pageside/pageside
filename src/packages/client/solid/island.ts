import { sharedConfig } from 'solid-js'
import { escape, resolveSSRNode, ssr } from 'solid-js/web'
import { isComponentName, isStatic, renderIsland } from '../server.ts'
import { Page } from './page.ts'

/** Is around all that a file with 'use client' exports, on the server. */
export function island(value: any, file: string, name: string) {
  if (!isComponentName(name) || typeof value !== 'function') return value

  const Island = (...args: [any]) => {
    if (!isStatic()) return value(...args)

    const context = sharedConfig.context!
    const { attributes, html } = renderIsland(file, name, args[0], (props, id) => {
      // The same as hydrate has in the browser.
      Object.assign(sharedConfig, { context: { ...context, id, count: 0, noHydrate: false } })
      try {
        return resolveSSRNode(escape(Page(value, props) as any))
      } finally {
        Object.assign(sharedConfig, { context })
      }
    })
    const written = Object.entries(attributes)
      .map(([key, text]) => ` ${key}="${text.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;')}"`).join('')
    return ssr(`<pageside-island${written} style="display:contents">${html}</pageside-island>`)
  }
  return Object.assign(Island, value)
}
