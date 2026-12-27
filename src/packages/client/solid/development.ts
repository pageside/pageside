import type { Component } from 'solid-js'
import { hydrate as start } from './browser.ts'

let started: Component<any> | undefined

/** As in browser.ts, but a page that is loaded again after it was saved keeps what hasn't changed. */
export function hydrate(component: Component<any>) {
  // refresh.ts replaces the components that have changed, so the page itself is always the same one.
  if (component === started) return

  if ('__pagesideStarted' in window) {
    // The packages have changed too, or it isn't a component that can be replaced.
    location.reload()
  } else {
    started = component
    Object.assign(window, { __pagesideStarted: true })
    start(component)
  }
}
