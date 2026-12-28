import { servePages, type Pages } from '../server.ts'
import { createElement, type ComponentType, type ReactNode } from 'react'
import { renderToStaticMarkup, renderToString } from 'react-dom/server.browser'

// React puts <title>, <meta> and <link> from the page in the head.
const document = (lang: string, body: ReactNode) => createElement('html', { lang }, createElement('body', null, body))

export const serve = (pages: Pages, clientPages: Pages) =>
  servePages<ComponentType<any>>(pages, clientPages, {
    document: ({ component, json, lang }) => renderToStaticMarkup(document(lang, createElement(component, JSON.parse(json)))),
    // There must be no <head> and nothing beside #root here: siblings would change the ids from useId, and they would not match
    // the browser's.
    client: ({ component, json, lang }) =>
      renderToString(document(lang, createElement('div', { id: 'root' }, createElement(component, JSON.parse(json))))),
  })
