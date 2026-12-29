// Runs Tailwind in Pageside.Engine, in the version that the app has. Tailwind.cs calls start, finish and build, and answers
// loadStylesheet and loadScript.
import { compile } from 'tailwindcss'

const sheets = new Map()
const scripts = new Map()
let result

/** Reads a file with CSS. What it became is in finish, since this is done when all promises are. */
globalThis.start = async (path, folder, source) => {
  result = { error: new Error('Tailwind did not finish.') }
  try {
    const { build, sources, root } = await compile(source, {
      base: folder,
      from: path,
      loadStylesheet: async (id, base) => JSON.parse(loadStylesheet(id, base)),
      loadModule: async (id, base) => ({ path: id, base, module: run(loadScript(id, base)) }),
    })
    sheets.set(path, build)
    result = { places: JSON.stringify({ sources, root }) }
  } catch (error) {
    result = { error }
  }
}

/** Tells where to look for the classes. */
globalThis.finish = () => {
  if (result.error) throw result.error
  return result.places
}

/** Gives the CSS for these classes, and all that came before them. */
globalThis.build = (path, names) => sheets.get(path)(JSON.parse(names))

/** Plugins, and settings from older versions. They don't have to run again when only the CSS has changed. */
function run(code) {
  if (!scripts.has(code)) {
    ;(0, eval)(code)
    scripts.set(code, globalThis.loaded.default ?? globalThis.loaded)
  }
  return scripts.get(code)
}

// What plugins expect to find in Node and in browsers.

globalThis.process = { env: {}, argv: [], versions: {}, platform: 'linux', cwd: () => '/' }
globalThis.console = { log() {}, info() {}, debug() {}, warn() {}, error() {} }

const digits = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/'
globalThis.atob = text => {
  let [bits, count, result] = [0, 0, '']
  for (const letter of text.replace(/[\s=]/g, '')) {
    bits = (bits << 6) | digits.indexOf(letter)
    count += 6
    if (count >= 8) {
      count -= 8
      result += String.fromCharCode((bits >> count) & 255)
    }
  }
  return result
}

globalThis.structuredClone = value => {
  if (value === null || typeof value !== 'object') return value
  if (Array.isArray(value)) return value.map(structuredClone)
  if (value instanceof Map) return new Map([...value].map(structuredClone))
  if (value instanceof Set) return new Set([...value].map(structuredClone))
  return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, structuredClone(item)]))
}
