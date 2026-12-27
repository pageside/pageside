// Translates what esbuild can't, with Babel in V8. It becomes one file, compiler.js, the first time it is needed.
import { transformSync } from '@babel/core'
import solid from 'babel-preset-solid'
import refresh from 'react-refresh/babel'

const kinds = {
  // Solid's templates are different in the browser and on the server.
  'solid-browser': { presets: [[solid, { generate: 'dom', hydratable: true }]] },
  'solid-server': { presets: [[solid, { generate: 'ssr', hydratable: true }]] },
  // Calls to $RefreshReg$ and $RefreshSig$, which tell React what to replace when a page is saved.
  'react-refresh': { plugins: [[refresh, { skipEnvCheck: true, emitFullSignatures: true }]] },
}

globalThis.compile = (code, file, kind) => {
  const extension = /\.[^.]+$/.exec(file)[0]
  try {
    const result = transformSync(code, {
      filename: file,
      sourceFileName: file.split('/').at(-1),
      sourceMaps: true,
      babelrc: false,
      configFile: false,
      browserslistConfigFile: false,
      parserOpts: { plugins: [...(/x$/.test(extension) ? ['jsx'] : []), ...(/^\.[cm]?ts/.test(extension) ? ['typescript'] : [])] },
      ...kinds[kind],
    })
    return JSON.stringify({ code: result.code, map: JSON.stringify(result.map) })
  } catch (error) {
    if (!error.loc) throw error
    // The message starts with the file, and ends with the place in the code.
    const [text] = error.message.replace(`${file}: `, '').replace(/ \(\d+:\d+\)/, '').split('\n')
    return JSON.stringify({ error: text, line: error.loc.line, column: error.loc.column })
  }
}
