// @ts-nocheck
// Small parts of Node that packages use when they are loaded. NodeParts.cs gives each a module of its own.

const missing = require('./missing.cjs')
/** The rest is missing, and says so when somebody uses it. */
const part = (name, known) => Object.assign(Object.create(missing(name)), known)

class AsyncLocalStorage {
  run(store, run, ...given) {
    const before = this.store
    this.store = store
    try {
      return run(...given)
    } finally {
      this.store = before
    }
  }
  exit(run, ...given) {
    return this.run(undefined, run, ...given)
  }
  getStore() {
    return this.store
  }
  enterWith(store) {
    this.store = store
  }
  disable() {
    this.store = undefined
  }
  static bind = run => run
  static snapshot = () => (run, ...given) => run(...given)
}

const random = length => {
  const { Buffer } = require('./buffer.cjs')
  return globalThis.crypto.getRandomValues(Buffer.alloc(length))
}
const channel = { hasSubscribers: false, publish() {}, subscribe() {}, unsubscribe: () => false, bindStore() {}, runStores: (_, run, self, ...given) => run.apply(self, given) }

module.exports = {
  async_hooks: () => part('async_hooks', { AsyncLocalStorage, AsyncResource: class { runInAsyncScope = (run, self, ...given) => run.apply(self, given) } }),
  console: () => globalThis.console,
  constants: () => ({}),
  crypto: () => part('crypto', {
    webcrypto: globalThis.crypto,
    getRandomValues: into => globalThis.crypto.getRandomValues(into),
    randomBytes: random,
    randomFillSync: into => globalThis.crypto.getRandomValues(into),
    randomUUID: () => globalThis.crypto.randomUUID(),
  }),
  diagnostics_channel: () => ({ channel: () => channel, hasSubscribers: () => false, subscribe() {}, unsubscribe: () => false, tracingChannel: () => ({ ...channel, traceSync: (run, _, self, ...given) => run.apply(self, given), tracePromise: (run, _, self, ...given) => run.apply(self, given) }) }),
  module: () => part('module', { builtinModules: [], isBuiltin: () => false, createRequire: () => name => { throw new Error(`Cannot find module '${name}'`) } }),
  os: () => part('os', { EOL: '\n', platform: () => 'browser', type: () => 'Browser', arch: () => '', release: () => '', homedir: () => '/', tmpdir: () => '/', hostname: () => '', cpus: () => [], endianness: () => 'LE' }),
  perf_hooks: () => part('perf_hooks', { performance: globalThis.performance }),
  querystring: () => {
    const parse = text => {
      const found = {}
      for (const [name, value] of new URLSearchParams(text)) found[name] = Object.hasOwn(found, name) ? [found[name], value].flat() : value
      return found
    }
    const stringify = values => Object.entries(values ?? {}).flatMap(([name, value]) => [value].flat().map(one => `${encodeURIComponent(name)}=${encodeURIComponent(one ?? '')}`)).join('&')
    return { parse, stringify, decode: parse, encode: stringify, escape: encodeURIComponent, unescape: decodeURIComponent }
  },
  'stream/web': () => Object.fromEntries(['ReadableStream', 'WritableStream', 'TransformStream', 'TextDecoderStream', 'TextEncoderStream'].map(name => [name, globalThis[name]])),
  string_decoder: () => ({
    StringDecoder: class {
      constructor(encoding = 'utf-8') {
        this.decoder = new TextDecoder(encoding === 'utf8' ? 'utf-8' : encoding)
      }
      write = bytes => this.decoder.decode(bytes, { stream: true })
      end = (bytes = new Uint8Array()) => this.decoder.decode(bytes)
    },
  }),
  timers: () => ({ setTimeout: globalThis.setTimeout, clearTimeout: globalThis.clearTimeout, setInterval: globalThis.setInterval, clearInterval: globalThis.clearInterval, setImmediate: globalThis.setImmediate ?? globalThis.setTimeout, clearImmediate: globalThis.clearImmediate ?? globalThis.clearTimeout }),
  tty: () => part('tty', { isatty: () => false }),
  'util/types': () => require('./util.cjs').types,
  worker_threads: () => part('worker_threads', { isMainThread: true, parentPort: null, workerData: null, threadId: 0 }),
}
