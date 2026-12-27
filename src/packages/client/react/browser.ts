import { createElement, type ComponentType } from 'react'
import { hydrateRoot } from 'react-dom/client'
import { readPage } from '../browser.ts'

/** Lets React take over the page that the server rendered. */
export function hydrate(component: ComponentType<any>) {
  const { json, root } = readPage()
  hydrateRoot(root, createElement(component, JSON.parse(json)))
}
