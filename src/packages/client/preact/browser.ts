import { createElement, hydrate as takeOver, type ComponentType } from 'preact'
import { useEffect } from 'preact/hooks'
import { readIslands, readPage } from '../browser.ts'
import { replaceHeadElements } from './head.ts'
import { withIds } from './ids.ts'

// The server has written them in the head. Only the title can change after that.
replaceHeadElements(({ type, props }) => {
  const title = type === 'title' ? [props.children].flat(Infinity).join('') : undefined
  useEffect(() => {
    if (title !== undefined) document.title = title
  }, [title])
  return null
})

/** Lets Preact take over the page that the server rendered. */
export function hydrate(component: ComponentType<any>) {
  const { json, root } = readPage()
  takeOver(createElement(component, JSON.parse(json)), root)
}

/** Lets Preact take over the islands from a file, and nothing else in the page. */
export function hydrateIslands(file: string, components: Record<string, unknown>) {
  for (const { element, name, id, props } of readIslands(file)) {
    takeOver(withIds(id, createElement(components[name] as ComponentType<any>, props)), element)
  }
}
