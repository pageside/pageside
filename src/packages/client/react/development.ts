import { refresh } from './refresh.ts'
import type { ComponentType } from 'react'
import * as browser from './browser.ts'

const started = new Set<string>()

// As in browser.ts, but a page that is loaded again after it was saved keeps its state.

export const hydrate = (component: ComponentType<any>) => start('', () => browser.hydrate(component))

export const hydrateIslands = (file: string, components: Record<string, unknown>) =>
  start(file, () => browser.hydrateIslands(file, components))

function start(name: string, run: () => void) {
  if (started.has(name)) {
    refresh()
  } else if (started.size === 0 && '__pagesideStarted' in window) {
    // The packages have changed too, so this is another copy of React than the one that shows the page.
    location.reload()
  } else {
    started.add(name)
    Object.assign(window, { __pagesideStarted: true })
    run()
  }
}
