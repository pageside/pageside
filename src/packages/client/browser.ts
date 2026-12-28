/** What the server left in the page: the view model as JSON, and the element that the page is in. */
export const readPage = () => ({
  json: document.getElementById('pageside-props')!.textContent!,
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
