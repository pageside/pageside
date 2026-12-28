import type { Component } from 'solid-js'
import { hydrate as hydrateRoot } from 'solid-js/web'
import { readIslands, readPage } from '../browser.ts'
import { Page } from './page.ts'

/** Lets Solid take over the page that the server rendered. */
export function hydrate(component: Component<any>) {
  const { json, root } = readPage()
  const props = JSON.parse(json)
  hydrateRoot(() => Page(component, props), root)
}

/** Lets Solid take over the islands from a file, and nothing else in the page. */
export function hydrateIslands(file: string, components: Record<string, unknown>) {
  for (const { element, name, id, props } of readIslands(file)) {
    hydrateRoot(() => Page(components[name] as Component<any>, props), element, { renderId: id })
  }
}
