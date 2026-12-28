/** How a library takes over a page and its islands, see browser.ts for each. */
export interface Hydration<Component> {
  hydrate(component: Component): void
  hydrateIslands(file: string, components: Record<string, unknown>): void
}

const started = new Set<string>()

/**
 * As without this, but a page that is loaded again after it was saved keeps its state.
 * @param refresh Shows the components that have been saved, in the place of the old ones.
 */
export function keepState<Component>({ hydrate, hydrateIslands }: Hydration<Component>, refresh: () => void): Hydration<Component> {
  return {
    hydrate: component => start('', () => hydrate(component)),
    hydrateIslands: (file, components) => start(file, () => hydrateIslands(file, components)),
  }

  function start(name: string, run: () => void) {
    if (started.has(name)) {
      refresh()
    } else if (started.size === 0 && '__pagesideStarted' in window) {
      // The packages have changed too, so this is another copy of the library than the one that shows the page.
      location.reload()
    } else {
      started.add(name)
      Object.assign(window, { __pagesideStarted: true })
      run()
    }
  }
}
