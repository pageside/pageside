import type { Component } from 'solid-js'
import * as browser from './browser.ts'

const started = new Map<string, Record<string, unknown>>()

// As in browser.ts, but a page that is loaded again after it was saved keeps what hasn't changed.

export const hydrate = (component: Component<any>) => start('', { component }, () => browser.hydrate(component))

export const hydrateIslands = (file: string, components: Record<string, unknown>) =>
  start(file, components, () => browser.hydrateIslands(file, components))

function start(name: string, components: Record<string, unknown>, run: () => void) {
  const before = started.get(name)
  // refresh.ts replaces the components that have changed, so what the page has is always the same ones.
  if (before && Object.keys(before).every(key => typeof before[key] !== 'function' || before[key] === components[key])) return

  if (before || started.size === 0 && '__pagesideStarted' in window) {
    // The packages have changed too, or it isn't a component that can be replaced.
    location.reload()
  } else {
    started.set(name, { ...components })
    Object.assign(window, { __pagesideStarted: true })
    run()
  }
}
