// What PostCSS and its plugins expect to find in Node. The engine only has the language. Files can be read, but nothing can be written,
// started or sent. NodeHost.cs has the functions that begin with __pageside.

const { root, isWindows, mode } = JSON.parse(__pagesideSettings())
const modules = (globalThis.__pagesideNode = {})

// Files. They have / in them on Windows too.

const clean = path => (isWindows ? String(path).replace(/\\/g, '/') : String(path))
const rootOf = path => (isWindows ? /^(?:[a-z]:)?\/?/i.exec(path)[0] : path[0] === '/' ? '/' : '')
const isAbsolute = path => rootOf(clean(path)).endsWith('/')

function normalize(path) {
  path = clean(path)
  const start = rootOf(path)
  const parts = []
  for (const part of path.slice(start.length).split('/')) {
    if (part === '..' && parts.length > 0 && parts.at(-1) !== '..') parts.pop()
    else if (part === '..' ? !start : part !== '' && part !== '.') parts.push(part)
  }
  return start + parts.join('/') + (parts.length > 0 && path.endsWith('/') ? '/' : '') || '.'
}

function resolve(...paths) {
  let path = root
  for (const next of paths.filter(Boolean)) path = isAbsolute(next) ? next : `${path}/${next}`
  path = normalize(path)
  return path === rootOf(path) ? path : path.replace(/\/$/, '')
}

const path = (modules.path = {
  sep: '/',
  delimiter: isWindows ? ';' : ':',
  isAbsolute,
  normalize,
  resolve,
  join: (...paths) => normalize(paths.filter(Boolean).join('/')),
  relative(from, to) {
    const [a, b] = [resolve(from).split('/'), resolve(to).split('/')]
    let same = 0
    while (same < a.length && same < b.length && a[same] === b[same]) same++
    return [...a.slice(same).filter(Boolean).map(() => '..'), ...b.slice(same)].join('/')
  },
  dirname(path) {
    path = clean(path).replace(/(?<=[^/])\/+$/, '')
    const [start, end] = [rootOf(path), path.lastIndexOf('/')]
    return end < start.length ? start || '.' : path.slice(0, end)
  },
  basename(path, end = '') {
    const name = clean(path).replace(/\/+$/, '').split('/').at(-1)
    return end !== '' && name !== end && name.endsWith(end) ? name.slice(0, -end.length) : name
  },
  extname: name => /(?<=[^/.][^/]*)\.[^./]*$/.exec(clean(name))?.[0] ?? '',
  parse(name) {
    const [base, ext] = [path.basename(name), path.extname(name)]
    return { root: rootOf(clean(name)), dir: path.dirname(name), base, ext, name: ext ? base.slice(0, -ext.length) : base }
  },
  format: ({ dir, base, name = '', ext = '' }) => (dir ? `${dir}/` : '') + (base ?? name + ext),
  toNamespacedPath: name => name,
})
path.posix = path.win32 = path
modules['path/posix'] = modules['path/win32'] = path

const pathOf = file => (file instanceof URL ? modules.url.fileURLToPath(file) : resolve(String(file)))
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
    const encoding = typeof options === 'string' ? options : options?.encoding
    return encoding ? __pagesideRead(pathOf(file), encoding) : bufferOf(__pagesideRead(pathOf(file), 'latin1'))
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

// Texts and bytes. C# goes between them, and each letter is a byte in latin1.

const nameOf = (encoding = 'utf8') => encoding.toLowerCase().replace('utf-8', 'utf8').replace('binary', 'latin1')

class Buffer extends Uint8Array {
  static from(value, encoding) {
    return typeof value === 'string' ? bufferOf(__pagesideConvert(value, nameOf(encoding), 'latin1')) : super.from(value)
  }
  static alloc = length => new Buffer(length)
  static isBuffer = value => value instanceof Buffer
  static isEncoding = name => ['utf8', 'latin1', 'base64', 'hex', 'ascii'].includes(nameOf(String(name)))
  static byteLength = text => Buffer.from(text).length
  static concat = list => Buffer.from(list.flatMap(bytes => [...bytes]))
  toString(encoding) {
    let text = ''
    for (let at = 0; at < this.length; at += 8192) text += String.fromCharCode(...this.subarray(at, at + 8192))
    return __pagesideConvert(text, 'latin1', nameOf(encoding))
  }
}
const bufferOf = text => {
  const bytes = new Buffer(text.length)
  for (let at = 0; at < text.length; at++) bytes[at] = text.charCodeAt(at)
  return bytes
}
modules.buffer = { Buffer }

modules.crypto = {
  createHash(algorithm) {
    let text = ''
    return {
      update(value) {
        text += Buffer.from(value).toString('latin1')
        return this
      },
      digest: encoding => (encoding ? bufferOf(__pagesideHash(algorithm, text)).toString(encoding) : bufferOf(__pagesideHash(algorithm, text))),
    }
  },
}

// Addresses. Most of them are to files.

const partsOf = address => /^([a-z][a-z0-9+.-]*:)?(?:\/\/([^/?#]*))?([^?#]*)(\?[^#]*)?(#.*)?$/is.exec(address)

class URL {
  constructor(address, base) {
    const [, protocol, host = '', name, search = '', hash = ''] = partsOf(String(address))
    if (!protocol && base === undefined) throw new TypeError(`Invalid URL: ${address}`)
    const from = protocol ? null : new URL(base)
    const whole = protocol ? name : name[0] === '/' ? name : `${from.pathname.replace(/[^/]*$/, '')}${name}`
    Object.assign(this, { protocol: protocol ?? from.protocol, host: protocol ? host : from.host, search, hash })
    this.pathname = whole.split('/').reduce((parts, part) => (part === '..' ? parts.slice(0, -1) : part === '.' ? parts : [...parts, part]), []).join('/')
    this.hostname = this.host.replace(/:\d+$/, '')
  }
  get href() {
    return `${this.protocol}${this.host || this.protocol === 'file:' ? '//' : ''}${this.host}${this.pathname}${this.search}${this.hash}`
  }
  toString() {
    return this.href
  }
}
modules.url = {
  URL,
  fileURLToPath: address => decodeURIComponent(new URL(String(address)).pathname).replace(isWindows ? /^\// : '', ''),
  parse(address) {
    const [href, protocol = null, host = null, name, search = null, hash = null] = partsOf(address)
    return { href, protocol, host, hostname: host?.replace(/:\d+$/, '') ?? null, pathname: name || null, path: (name || '') + (search ?? '') || null, search, query: search?.slice(1) ?? null, hash }
  },
  format: ({ href, protocol, host, pathname, search, hash }) => href ?? `${protocol ?? ''}${host ? `//${host}` : ''}${pathname ?? ''}${search ?? ''}${hash ?? ''}`,
  resolve: (from, to) => (partsOf(to)[1] ? to : new URL(to, new URL(from, 'none:/')).href.replace(/^none:/, '')),
  pathToFileURL: file => new URL(`file://${isWindows ? '/' : ''}${encodeURI(resolve(file)).replace(/[?#]/g, encodeURIComponent)}`),
}

// The rest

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

const nothing = () => {}
const console = (modules.console = { log: nothing, info: nothing, debug: nothing, warn: nothing, error: nothing, trace: nothing, time: nothing, timeEnd: nothing })
const performance = { now: () => Date.now(), mark: nothing, measure: nothing }
const output = { isTTY: false, write: () => true, on: nothing }
const process = (modules.process = {
  env: { NODE_ENV: mode },
  argv: ['node'],
  execArgv: [],
  version: 'v22.12.0',
  versions: { node: '22.12.0' },
  platform: isWindows ? 'win32' : 'linux',
  arch: 'x64',
  pid: 1,
  stdout: output,
  stderr: output,
  cwd: () => root,
  nextTick: (run, ...given) => void Promise.resolve().then(() => run(...given)),
  hrtime: Object.assign(() => [Math.floor(Date.now() / 1000), 0], { bigint: () => BigInt(Date.now()) * 1000000n }),
  memoryUsage: () => ({ heapUsed: 0 }),
  emitWarning: nothing,
  on: nothing,
  once: nothing,
  off: nothing,
})

modules.os = { EOL: '\n', platform: () => process.platform, type: () => process.platform, arch: () => 'x64', release: () => '', homedir: () => root, tmpdir: () => root, cpus: () => [] }
modules.tty = { isatty: () => false }
modules.perf_hooks = { performance }
modules.constants = fs.constants

modules.util = {
  TextEncoder: class {
    encode = (text = '') => Uint8Array.from(Buffer.from(text))
  },
  TextDecoder: class {
    decode = (bytes = []) => Buffer.from(bytes).toString().replace(/^\ufeff/, '')
  },
  promisify: run => (...given) => new Promise((resolve, reject) => run(...given, (error, answer) => (error ? reject(error) : resolve(answer)))),
  inherits: (type, from) => void Object.setPrototypeOf(type.prototype, from.prototype),
  deprecate: run => run,
  debuglog: () => nothing,
  inspect: value => (typeof value === 'object' ? JSON.stringify(value) : String(value)),
  format: (...given) => given.map(modules.util.inspect).join(' '),
  stripVTControlCharacters: text => text,
  styleText: (_, text) => text,
  types: {},
}

// Older packages call it as a function.
function EventEmitter() {}
Object.assign(EventEmitter.prototype, {
  on(name, run) {
    const all = (this.pagesideEvents ??= {})
    all[name] = [...(all[name] ?? []), run]
    return this
  },
  off(name, run) {
    const all = (this.pagesideEvents ??= {})
    all[name] = (all[name] ?? []).filter(other => other !== run)
    return this
  },
  once(name, run) {
    const only = (...given) => (this.off(name, only), run.apply(this, given))
    return this.on(name, only)
  },
  emit(name, ...given) {
    const all = this.pagesideEvents?.[name] ?? []
    all.forEach(run => run.apply(this, given))
    return all.length > 0
  },
})
EventEmitter.prototype.addListener = EventEmitter.prototype.on
EventEmitter.prototype.removeListener = EventEmitter.prototype.off
modules.events = Object.assign(EventEmitter, { EventEmitter })

const assert = (modules.assert = (value, message) => {
  if (!value) throw message instanceof Error ? message : new Error(message ?? 'The assertion is false.')
})
Object.assign(assert, { ok: assert, equal: (a, b, message) => assert(a == b, message), strictEqual: (a, b, message) => assert(Object.is(a, b), message) })

// Packages can import more than they use. It is an error first when they use it.
for (const name of [
  'async_hooks', 'child_process', 'cluster', 'dns', 'http', 'http2', 'https', 'inspector', 'net', 'querystring', 'readline', 'readline/promises', 'stream',
  'stream/promises', 'string_decoder', 'timers/promises', 'tls', 'v8', 'vm', 'worker_threads', 'zlib',
]) {
  const missing = new Proxy({}, {
    get: (_, key) => typeof key === 'symbol' || key === '__esModule' || key === 'then' ? undefined : function () {
      throw new Error(`${String(key)} in ${name} is something in Node that Pageside doesn't have.`)
    },
  })
  // The bundler copies what a module has to an object with the same prototype.
  modules[name] = Object.create(missing)
}

// Modules that aren't known until the plugins run, such as those that somebody has written in the CSS

const loaded = (globalThis.__pagesideLoaded = new Map())
const sources = new Map()

/** @param id The name of a package, or the path to a file. */
const load = (globalThis.__pagesideRequire = id => {
  id = modules.module.isBuiltin(id) ? id.replace('node:', '') : id
  if (modules[id]) return modules[id]
  id = id[0] === '.' || isAbsolute(id) ? resolve(id) : id
  // The app's own files can be saved while it runs.
  if (!loaded.has(id) || (isAbsolute(id) && !id.includes('/node_modules/'))) {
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
  createRequire: from => Object.assign(id => load(id[0] === '.' ? path.join(path.dirname(String(from).startsWith('file:') ? modules.url.fileURLToPath(from) : from), id) : id), { resolve: id => id, cache: {} }),
}
modules.module.builtinModules = Object.keys(modules)
globalThis.__pagesideRequireFrom = modules.module.createRequire

// Packages that are written for one kind of computer, and what they would only be in the way of

const packages = {
  jiti: {
    createJiti() {
      const cache = {}
      const run = file => {
        const filename = String(file).startsWith('file:') ? modules.url.fileURLToPath(file) : file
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

Object.assign(globalThis, timers, {
  Buffer,
  URL,
  TextEncoder: modules.util.TextEncoder,
  TextDecoder: modules.util.TextDecoder,
  atob: text => __pagesideConvert(text, 'base64', 'latin1'),
  btoa: text => __pagesideConvert(text, 'latin1', 'base64'),
  console,
  global: globalThis,
  performance,
  process,
  queueMicrotask: run => void Promise.resolve().then(run),
  require: modules.module.createRequire(`${root}/index.js`),
  structuredClone(value) {
    if (value === null || typeof value !== 'object') return value
    if (Array.isArray(value)) return value.map(structuredClone)
    if (value instanceof Date) return new Date(value)
    if (value instanceof Map) return new Map([...value].map(structuredClone))
    if (value instanceof Set) return new Set([...value].map(structuredClone))
    return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, structuredClone(item)]))
  },
})
