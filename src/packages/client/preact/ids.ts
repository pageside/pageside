import { createElement, type Component, type ComponentChildren, type VNode } from 'preact'

/** Lets the ids from useId in an island start with something of their own, since Preact counts from the start in each. */
export const withIds = (id: string, content: VNode) => createElement(Ids, { id }, content)

function Ids(this: Component, { id, children }: { id: string; children?: ComponentChildren }) {
  // Suspense does the same for what is in it. It is what Preact calls _mask, and there is no other way to choose it.
  const self = this as { __m?: [start: string, count: number] }
  self.__m ??= [id, 0]
  return children
}
