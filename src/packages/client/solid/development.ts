import type { Component } from 'solid-js'
import { hydrate as start } from './browser.ts'

/** As in browser.ts, but the page is shown again from the start after it was saved. */
export function hydrate(component: Component<any>) {
  if ('__pagesideStarted' in window) {
    location.reload()
  } else {
    Object.assign(window, { __pagesideStarted: true })
    start(component)
  }
}
