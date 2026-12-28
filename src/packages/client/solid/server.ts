import { servePages, type Page as About, type Pages } from '../server.ts'
import { sharedConfig, type Component } from 'solid-js'
import { escape, generateHydrationScript, renderToString, ssr } from 'solid-js/web'
import { Page } from './page.ts'

// Solid adds what the page has in <Title>, <Meta> and <Link> before </head>.
const staticDocument = ['<html lang="', '"><head></head><body>', '</body></html>']
const clientDocument = ['<html lang="', '"><head>', '</head><body><div id="root">', '</div></body></html>']

// Solid uses setTimeout to clean up after a page. The engine has no timers, so the cleanup runs as soon as the page is done.
const cleanups: (() => void)[] = []
if (!('setTimeout' in globalThis)) {
  Object.assign(globalThis, {
    setTimeout(run: () => void, delay = 0) {
      if (delay > 0) throw new Error('Timers are not available when a page renders on the server.')
      cleanups.push(run)
    },
  })
}

function render(write: () => unknown) {
  try {
    return renderToString(write as any)
  } finally {
    cleanups.splice(0).forEach(run => run())
  }
}

// What tells the browser where text begins and ends.
const marks = new Set(['<!--$-->', '<!--/-->', '<!--!$-->'])

// Script and CSS, a tag with its attributes, a comment, or text. What a user has written can look like a mark in the first two.
const pieces = /<(script|style)\b[^]*?<\/\1>|<\/?[a-z](?:"[^"]*"|'[^']*'|[^"'>])*>|<!--[^]*?-->|<[/!?]*[^]?|[^<]+/gi

/** Takes away the marks everywhere but in the islands, since the browser takes over nothing else. */
function withoutMarks(html: string) {
  let isIsland = false
  return html.match(pieces)!.filter(piece => {
    if (piece.startsWith('<pageside-island ')) isIsland = true
    else if (piece === '</pageside-island>') isIsland = false
    return isIsland || !marks.has(piece)
  }).join('')
}

const show = ({ component, json }: About<Component<any>>) => escape(Page(component, JSON.parse(json)) as any)

export const serve = (pages: Pages, clientPages: Pages) =>
  servePages<Component<any>>(pages, clientPages, {
    document(page) {
      const html = withoutMarks(render(() => {
        // Without it, Solid writes on each element what the browser needs to find it.
        Object.assign(sharedConfig.context!, { noHydrate: true })
        return ssr(staticDocument, escape(page.lang), show(page))
      }))
      return html.includes('<pageside-island ') ? html.replace('<head>', () => `<head>${generateHydrationScript()}`) : html
    },
    client: page => render(() => ssr(clientDocument, escape(page.lang), generateHydrationScript(), show(page))),
  })
