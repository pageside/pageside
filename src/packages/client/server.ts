import './engine.ts'

/** The modules with the pages, by the names that `[Page]` has in C#. */
export type Pages = Record<string, unknown>

export interface Page<Component> {
  component: Component
  /** The view model. */
  json: string
  lang: string
}

/** Each returns a whole document. .NET adds what the browser needs right after `<head>` and before `</body>`. */
export interface Renderers<Component> {
  /** For a page that only the server has. */
  document: (page: Page<Component>) => string
  /** For a page that the browser takes over. It is in an element with the id root. */
  client: (page: Page<Component>) => string
}

/**
 * Gives .NET a function that renders a page, which .NET finds by its name. It returns the document, and the files with islands in it.
 * @param pages The ones that only the server has.
 * @param clientPages The ones that start with 'use client'.
 */
export function servePages<Component>(pages: Pages, clientPages: Pages, render: Renderers<Component>) {
  Object.assign(globalThis, {
    __pagesideRender(name: string, json: string, lang: string) {
      const page = (pages[name] ?? clientPages[name]) as { default?: Component } | undefined
      if (!page?.default) throw new Error(`Pages/${name}.tsx is missing or has no default export.`)
      const about = { component: page.default, json, lang }
      return name in clientPages ? [render.client(about)] : renderStatic(() => render.document(about))
    },
  })
}

// An island is a component from a file with 'use client', where a page that only the server has uses it. The browser takes over the
// island and nothing else. islands.ts reads what is written here.

/** The files with islands so far, while something is rendered that only the server has. */
let files: Set<string> | undefined
let count = 0

function renderStatic(render: () => string) {
  files = new Set()
  count = 0
  try {
    const html = render()
    return [html, ...files]
  } finally {
    files = undefined
  }
}

/** Whether a component from a file with 'use client' becomes an island here. In another island it is like any component. */
export const isStatic = () => files !== undefined

/** What else such a file exports is used as it is. */
export const isComponentName = (name: string) => name === 'default' || /^[A-Z]/.test(name)

/**
 * Renders an island.
 * @param file What the browser knows the file by.
 * @param name What the component is exported as.
 * @param render Gets the same props as the browser will, and what ids in the island start with.
 */
export function renderIsland(file: string, name: string, props: object, render: (props: any, id: string) => string) {
  const json = toJson(props, name === 'default' ? file.split('.').at(-1)! : name)
  const id = `i${count++}-`
  const before = files!
  before.add(file)
  files = undefined
  try {
    const html = render(JSON.parse(json), id)
    return { attributes: { 'data-file': file, 'data-name': name, 'data-id': id, 'data-props': json }, html }
  } finally {
    files = before
  }
}

function toJson(props: object, component: string) {
  return JSON.stringify(props, function (this: Record<string, unknown>, key, value) {
    // Dates have become strings in the value already.
    const kind = kindOf(this[key])
    if (kind) {
      throw new Error(
        `<${component}> can't be given '${key}', since it is ${kind}. The component runs in the browser and the page around it only `
        + `on the server, so it can only be given what can be written as JSON.`)
    }
    return value
  })
}

function kindOf(value: unknown) {
  if (typeof value === 'function') return 'a function'
  if (typeof value === 'bigint' || typeof value === 'symbol') return `a ${typeof value}`
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return
  // An element in React, and what one becomes on the server in Solid.
  if ('$$typeof' in value || 't' in value && Object.keys(value).length === 1 && typeof value.t === 'string') return 'an element'
  const prototype = Object.getPrototypeOf(value)
  if (prototype !== null && prototype !== Object.prototype) return `a ${prototype.constructor?.name}`
}
