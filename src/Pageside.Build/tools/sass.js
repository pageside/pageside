// Turns Sass into CSS, with the version of Sass that the app has. find and read are from C#.
import { compileString, Logger } from 'sass'

globalThis.compile = (url, source, find, read) => {
  const syntax = path => (path.endsWith('.sass') ? 'indented' : path.endsWith('.css') ? 'css' : 'scss')
  const importer = {
    canonicalize: (path, { containingUrl }) => {
      const found = find(path, String(containingUrl ?? url))
      return found ? new URL(found) : null
    },
    load: file => ({ contents: read(String(file)), syntax: syntax(String(file)), sourceMapUrl: file }),
  }
  try {
    const { css, sourceMap } = compileString(source, {
      url: new URL(url), syntax: syntax(url), importer, importers: [importer], logger: Logger.silent, sourceMap: true, sourceMapIncludeSources: true,
    })
    return JSON.stringify({ css, map: JSON.stringify(sourceMap) })
  } catch (error) {
    if (!error.span) throw error
    const { start, url: file } = error.span
    return JSON.stringify({ error: error.sassMessage, file: String(file ?? url), line: start.line + 1, column: start.column })
  }
}
