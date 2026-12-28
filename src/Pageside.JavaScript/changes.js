// Keeps an open page up to date with its files. Only there during development.
const about = new URL(import.meta.url).searchParams
const message = document.createElement('pre')
// The browser only takes new CSS with this, if the app has a Content-Security-Policy.
const { nonce } = document.querySelector('script[src*="/pageside/changes.js"]')

new EventSource(`/pageside/changes${new URL(import.meta.url).search}`).onmessage = async ({ data }) => {
  const { error, version, script, islands, styles } = JSON.parse(data)
  // Without a page, it is the error that is shown.
  if (!about.has('page') || (!error && !styles)) return location.reload()

  show(error)
  if (error) return
  // Something has changed that only the server has.
  if ((version ?? '') !== about.get('version')) return location.reload()

  const links = [...document.querySelectorAll('link[rel="stylesheet"][href^="/pageside/"]')]
  for (const href of styles.filter(style => !links.some(link => link.getAttribute('href') === style))) {
    const link = Object.assign(document.createElement('link'), { rel: 'stylesheet', href, nonce })
    // The old one stays until the new one is there, so that the page always has its looks.
    await new Promise(done => {
      link.onload = link.onerror = done
      document.head.append(link)
    })
  }
  links.filter(link => !styles.includes(link.getAttribute('href'))).forEach(link => link.remove())

  const files = new Set([...document.querySelectorAll('pageside-island')].map(island => island.dataset.file))
  // Nothing happens if it is the one that the page has already.
  for (const url of script ? [script] : [...files].map(file => islands[file])) await import(url)
}

function show(error) {
  message.remove()
  if (!error) return
  message.textContent = error
  message.setAttribute('role', 'alert')
  message.style = 'position: fixed; inset: auto 0 0; z-index: 2147483647; margin: 0; padding: 1rem; max-height: 50vh; '
    + 'overflow: auto; background: #400; color: #fff; font: 14px/1.4 monospace; white-space: pre-wrap'
  document.body.append(message)
}
