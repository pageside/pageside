import { createElement, type ComponentType } from 'react'
import { hydrateRoot } from 'react-dom/client'
import { readIslands, readPage } from '../browser.ts'

/** Lets React take over the page that the server rendered. */
export function hydrate(component: ComponentType<any>) {
  const { json, root } = readPage()
  hydrateRoot(root, createElement(component, JSON.parse(json)))
}

/** Lets React take over the islands from a file, and nothing else in the page. */
export function hydrateIslands(file: string, components: Record<string, unknown>) {
  for (const { element, name, id, props } of readIslands(file)) {
    hydrateRoot(element, createElement(components[name] as ComponentType<any>, props), { identifierPrefix: id })
  }
}
