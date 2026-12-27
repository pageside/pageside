import { refresh } from './refresh.ts'
import type { ComponentType } from 'react'
import { hydrate as start } from './browser.ts'

let hasStarted = false

/** As in browser.ts, but a page that is loaded again after it was saved keeps its state. */
export function hydrate(component: ComponentType<any>) {
  if (hasStarted) {
    refresh()
  } else if ('__pagesideStarted' in window) {
    // The packages have changed too, so this is another copy of React than the one that shows the page.
    location.reload()
  } else {
    hasStarted = true
    Object.assign(window, { __pagesideStarted: true })
    start(component)
  }
}
