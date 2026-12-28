import { servePages, type Pages } from '../server.ts'
import { createElement, type ComponentType, type VNode } from 'preact'
import { renderToString } from 'preact-render-to-string'
import { elementOf, replaceHeadElements } from './head.ts'

/** What the page has for its head so far. */
let head = ''

replaceHeadElements(given => {
  head += renderToString(elementOf(given))
  return null
})

function document(lang: string, content: VNode<any>) {
  head = ''
  const body = renderToString(content)
  return renderToString(createElement('html', { lang },
    createElement('head', { dangerouslySetInnerHTML: { __html: head } }),
    createElement('body', { dangerouslySetInnerHTML: { __html: body } })))
}

export const serve = (pages: Pages, clientPages: Pages) =>
  servePages<ComponentType<any>>(pages, clientPages, {
    document: ({ component, json, lang }) => document(lang, createElement(component, JSON.parse(json))),
    client: ({ component, json, lang }) =>
      document(lang, createElement('div', { id: 'root' }, createElement(component, JSON.parse(json)))),
  })
