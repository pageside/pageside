/** What the server left in the page: the view model as JSON, and the element that the page is in. */
export const readPage = () => ({
  json: document.getElementById('pageside-props')!.textContent!,
  root: document.getElementById('root')!,
})
