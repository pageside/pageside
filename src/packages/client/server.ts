import './v8.ts'

/** The modules with the pages, by the names that `[Page]` has in C#. */
export type Pages = Record<string, unknown>

/**
 * Gives .NET a function that renders a page. V8 finds it by its name.
 * @param render Returns a whole document with the page in an element with the id root. .NET adds what the browser
 * needs right after `<head>` and before `</body>`.
 */
export function servePages<Component>(
  pages: Pages,
  render: (page: { component: Component; json: string; lang: string }) => string,
) {
  Object.assign(globalThis, {
    __pagesideRender(name: string, json: string, lang: string) {
      const page = pages[name] as { default?: Component } | undefined
      if (!page?.default) throw new Error(`Pages/${name}.tsx is missing or has no default export.`)
      return render({ component: page.default, json, lang })
    },
  })
}
