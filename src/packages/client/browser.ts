/** What the server left in the page: the view model as JSON, and the element that the page is in. */
export const readPage = () => ({
  // It is the last one. HTML from a user can have an element with the same id, but it comes before.
  json: [...document.querySelectorAll('script#pageside-props')].at(-1)!.textContent!,
  root: document.getElementById('root')!,
})

/** The islands that the server rendered with components from a file. */
export const readIslands = (file: string) =>
  [...document.querySelectorAll<HTMLElement>('pageside-island')]
    .filter(element => element.dataset.file === file)
    .map(element => ({
      element,
      name: element.dataset.name!,
      /** What ids in the island start with. */
      id: element.dataset.id!,
      props: JSON.parse(element.dataset.props!),
    }))
