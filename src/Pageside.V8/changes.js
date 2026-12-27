// Keeps an open page up to date with its files. Only there during development.
const since = new URL(import.meta.url).searchParams.get('since')
const page = document.getElementById('pageside-props')?.dataset.page
const message = document.createElement('pre')

new EventSource(`/pageside/changes?since=${since}&page=${encodeURIComponent(page ?? '')}`).onmessage = async ({ data }) => {
  const { error, script, styles } = JSON.parse(data)
  // Without a page, it is the error that is shown.
  if (!page || (!error && !script)) return location.reload()

  show(error)
  if (error) return

  const links = [...document.querySelectorAll('link[rel="stylesheet"][href^="/pageside/"]')]
  for (const href of styles.filter(style => !links.some(link => link.getAttribute('href') === style))) {
    const link = Object.assign(document.createElement('link'), { rel: 'stylesheet', href })
    // The old one stays until the new one is there, so that the page always has its looks.
    await new Promise(done => {
      link.onload = link.onerror = done
      document.head.append(link)
    })
  }
  links.filter(link => !styles.includes(link.getAttribute('href'))).forEach(link => link.remove())

  // Nothing happens if it is the one that the page has already.
  await import(script)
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
