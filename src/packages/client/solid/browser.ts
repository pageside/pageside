import type { Component } from 'solid-js'
import { hydrate as hydrateRoot } from 'solid-js/web'
import { readPage } from '../browser.ts'
import { Page } from './page.ts'

/** Lets Solid take over the page that the server rendered. */
export function hydrate(component: Component<any>) {
  const { json, root } = readPage()
  const props = JSON.parse(json)
  hydrateRoot(() => Page(component, props), root)
}
