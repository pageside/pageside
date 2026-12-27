// Makes the CSS for the classes that an app uses, with the version of Tailwind that the app has. load and bundle are from C#.
import { compile } from 'tailwindcss'

const sheets = new Map()

/** Reads a file with CSS. Returns where to look for the classes. */
globalThis.start = async (path, folder, source, load, bundle) => {
  const { build, sources, root } = await compile(source, {
    base: folder,
    loadStylesheet: async (id, base) => JSON.parse(await load(id, base)),
    loadModule: async (id, base) => {
      const module = { exports: {} }
      new Function('module', 'exports', await bundle(id, base))(module, module.exports)
      return { path: id, base, module: module.exports.default ?? module.exports }
    },
  })
  sheets.set(path, build)
  return JSON.stringify({ sources, root })
}

globalThis.build = (path, words) => sheets.get(path)(JSON.parse(words))
