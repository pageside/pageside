// What PostCSS and its plugins expect to find in Node. Most of it is the same as pages have on the server, in packages/client. Some files can
// be read, but nothing can be written, started or sent. NodeHost.cs has the functions that begin with __pageside.

import '@pageside/client/engine.ts'
import assert from '@pageside/client/node/assert.cjs'
import EventEmitter from '@pageside/client/node/events.cjs'
import findMissing from '@pageside/client/node/missing.cjs'
import others from '@pageside/client/node/others.cjs'
import makePath from '@pageside/client/node/paths.cjs'
import stream from '@pageside/client/node/stream.cjs'
import makeUrl from '@pageside/client/node/urls.cjs'
import util from '@pageside/client/node/util.cjs'

const { root, isWindows, mode } = JSON.parse(__pagesideSettings())
const path = makePath(root, isWindows)
const url = makeUrl(path.resolve, isWindows)
const modules = (globalThis.__pagesideNode = {
  assert, buffer: { Buffer, atob, btoa }, events: EventEmitter, path, 'path/posix': path, 'path/win32': path, stream, url, util,
  ...Object.fromEntries(Object.entries(others).map(([name, make]) => [name, make()])),
})

// Files. They have / in them on Windows too.

const pathOf = file => (file instanceof URL ? url.fileURLToPath(file) : path.resolve(String(file)))
const failure = (code, text, file) => Object.assign(new Error(`${code}: ${text}, '${file}'`), { code, path: file })

const fs = (modules.fs = {
  existsSync: file => __pagesideStat(pathOf(file)) !== '',
  statSync(file, options) {
    const about = __pagesideStat(pathOf(file))
    if (about === '') {
      if (options?.throwIfNoEntry === false) return undefined
      throw failure('ENOENT', 'no such file or directory', file)
    }
    const { isFile, size, mtimeMs } = JSON.parse(about)
    const is = answer => () => answer
    return { size, mtimeMs, mtime: new Date(mtimeMs), isFile: is(isFile), isDirectory: is(!isFile), isSymbolicLink: is(false), isFIFO: is(false) }
  },
  readFileSync(file, options) {
    if (!fs.statSync(file).isFile()) throw failure('EISDIR', 'illegal operation on a directory', file)
    const whyNot = __pagesideWhyNot(pathOf(file))
    if (whyNot) throw Object.assign(new Error(whyNot), { code: 'EACCES', path: file })
    const encoding = typeof options === 'string' ? options : options?.encoding
    return encoding ? __pagesideRead(pathOf(file), encoding) : Buffer.from(__pagesideRead(pathOf(file), 'latin1'), 'latin1')
  },
  readdirSync(folder, options) {
    if (!fs.statSync(folder).isDirectory()) throw failure('ENOTDIR', 'not a directory', folder)
    const names = JSON.parse(__pagesideList(pathOf(folder)))
    return options?.withFileTypes ? names.map(name => Object.assign(fs.statSync(path.join(pathOf(folder), name)), { name, parentPath: folder })) : names
  },
  accessSync: file => void fs.statSync(file),
  realpathSync: file => pathOf(file),
  readlinkSync(file) {
    throw failure('EINVAL', 'invalid argument', file)
  },
  constants: { F_OK: 0, R_OK: 4 },
  promises: {},
})
fs.lstatSync = fs.statSync
for (const name of ['stat', 'lstat', 'readFile', 'readdir', 'access', 'realpath', 'readlink']) {
  const read = fs[`${name}Sync`]
  fs.promises[name] = async (...given) => read(...given)
  fs[name] = (...given) => {
    const done = given.pop()
    fs.promises[name](...given).then(answer => done(null, answer), done)
  }
}
fs.exists = (file, done) => done(fs.existsSync(file))
fs.realpathSync.native = fs.realpathSync
fs.realpath.native = fs.realpath
modules['fs/promises'] = fs.promises

modules.crypto = Object.assign(Object.create(modules.crypto), {
  createHash(algorithm) {
    let text = ''
    return {
      update(value, encoding) {
        text += Buffer.from(value, encoding).toString('latin1')
        return this
      },
      digest(encoding) {
        const hash = Buffer.from(__pagesideHash(algorithm, text), 'latin1')
        return encoding ? hash.toString(encoding) : hash
      },
    }
  },
})

const never = { ref: () => never, unref: () => never, hasRef: () => false }
const timers = (modules.timers = {
  // Nothing waits here. What would have come long after is only to take care of memory.
  setTimeout(run, delay = 0, ...given) {
    if (delay < 1000) Promise.resolve().then(() => run(...given))
    return never
  },
  setInterval: () => never,
  setImmediate: (run, ...given) => timers.setTimeout(run, 0, ...given),
  clearTimeout() {},
  clearInterval() {},
  clearImmediate() {},
})

const process = (modules.process = Object.assign(globalThis.process, {
  env: { NODE_ENV: mode },
  argv: ['node'],
  version: 'v22.12.0',
  versions: { node: '22.12.0' },
  platform: isWindows ? 'win32' : 'linux',
  arch: 'x64',
  cwd: () => root,
}))
Object.assign(modules.os, { platform: () => process.platform, type: () => process.platform, arch: () => 'x64', homedir: () => root, tmpdir: () => root })
modules.constants = fs.constants

// Packages can import more than they use. It is an error first when they use it.
for (const name of [
  'child_process', 'cluster', 'dns', 'http', 'http2', 'https', 'inspector', 'net', 'readline', 'readline/promises', 'stream/promises', 'timers/promises',
  'tls', 'v8', 'vm', 'zlib',
]) modules[name] = findMissing(name)

// Modules that aren't known until the plugins run, such as those that somebody has written in the CSS

const loaded = (globalThis.__pagesideLoaded = new Map())
const sources = new Map()

/** @param id The name of a package, or the path to a file. */
const load = (globalThis.__pagesideRequire = id => {
  id = modules.module.isBuiltin(id) ? id.replace('node:', '') : id
  if (modules[id]) return modules[id]
  id = id[0] === '.' || path.isAbsolute(id) ? path.resolve(id) : id
  // The app's own files can be saved while it runs.
  if (!loaded.has(id) || (path.isAbsolute(id) && !id.includes('/node_modules/'))) {
    const source = __pagesideLoad(id)
    if (sources.get(id) !== source) {
      ;(0, eval)(source)
      sources.set(id, source)
    }
  }
  return loaded.get(id)
})
modules.module = {
  builtinModules: [],
  isBuiltin: name => Object.hasOwn(modules, name.replace('node:', '')),
  createRequire: from => Object.assign(id => load(id[0] === '.' ? path.join(path.dirname(String(from).startsWith('file:') ? url.fileURLToPath(from) : from), id) : id), { resolve: id => id, cache: {} }),
}
modules.module.builtinModules = Object.keys(modules)
globalThis.__pagesideRequireFrom = modules.module.createRequire

// Packages that are written for one kind of computer, and what they would only be in the way of

const packages = {
  jiti: {
    createJiti() {
      const cache = {}
      const run = file => {
        const filename = String(file).startsWith('file:') ? url.fileURLToPath(file) : file
        cache[filename] = { filename }
        return load(filename)
      }
      return Object.assign(run, { cache, import: async (file, { default: isDefault } = {}) => (isDefault ? (run(file).default ?? run(file)) : run(file)) })
    },
  },
  // Pageside.Compiler does the same with the CSS that comes out in the end.
  lightningcss: { Features: {}, browserslistToTargets: () => ({}), transform: ({ code }) => ({ code, warnings: [] }) },
  '@tailwindcss/oxide': {
    /** Looks for classes. */
    Scanner: class {
      constructor({ sources = [] }) {
        this.sources = JSON.stringify(sources)
      }
      scan = () => JSON.parse(__pagesideScan(this.sources))
      // They change all the time, so the CSS is made again in each build.
      files = []
      globs = [{ base: root, pattern: '**/*' }]
    },
  },
}
Object.assign(modules, packages)

Object.assign(globalThis, timers, { require: modules.module.createRequire(`${root}/index.js`) })
