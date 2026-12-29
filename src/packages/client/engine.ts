// The engine has the JavaScript language but not the web APIs. These are the ones that packages expect to find on a server:
// https://min-common-api.proposal.wintertc.org, and a little of what Node has. Import this file before them. A page is rendered at once, so
// nothing that takes time ever comes back: timers don't go off, and nothing can be fetched.

import { Buffer } from './node/buffer.cjs'
import process from './node/process.cjs'
import { structuredClone } from './web/clone.ts'
import { atob, btoa, TextDecoder, TextEncoder } from './web/encoding.ts'
import { AbortController, AbortSignal, CustomEvent, DOMException, ErrorEvent, Event, EventTarget, MessageEvent } from './web/events.ts'
import { Blob, fetch, File, FormData, Headers, Request, Response } from './web/fetch.ts'
import { URL, URLSearchParams } from './web/url.ts'

declare const __pagesideLog: (level: string, message: string) => void
/** Gives letters that nobody can guess. Each is a byte. */
declare const __pagesideRandom: (count: number) => string

const log = (level: string) => (...args: unknown[]) =>
  __pagesideLog(level, args.map(a => (a instanceof Error ? (a.stack ?? a.message) : String(a))).join(' '))
const nothing = () => {}

let timers = 0
const start = () => ++timers
const begin = Date.now()

const crypto = {
  getRandomValues<T extends ArrayBufferView>(into: T) {
    const bytes = new Uint8Array(into.buffer, into.byteOffset, into.byteLength)
    const letters = __pagesideRandom(bytes.length)
    for (let at = 0; at < bytes.length; at++) bytes[at] = letters.charCodeAt(at)
    return into
  },
  randomUUID() {
    const bytes = crypto.getRandomValues(new Uint8Array(16))
    bytes[6] = (bytes[6]! & 15) | 64
    bytes[8] = (bytes[8]! & 63) | 128
    return Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('').replace(/^(.{8})(.{4})(.{4})(.{4})/, '$1-$2-$3-$4-')
  },
}

const available: Record<string, unknown> = {
  self: globalThis,
  // Packages use these without asking first when they aren't in a browser. That there is no process.versions.node says that it isn't Node.
  global: globalThis, Buffer, process,
  navigator: { userAgent: 'Pageside', language: 'en-US', languages: ['en-US'], platform: '', hardwareConcurrency: 1, onLine: true },
  console: {
    log: log('info'), info: log('info'), debug: log('info'), warn: log('warn'), error: log('error'), trace: log('info'), dir: log('info'), table: log('info'),
    group: log('info'), groupCollapsed: log('info'), groupEnd: nothing, time: nothing, timeEnd: nothing, timeLog: nothing, count: nothing,
    assert: (isRight: unknown, ...args: unknown[]) => isRight || log('error')('Assertion failed:', ...args),
  },

  setTimeout: start, setInterval: start, setImmediate: start, clearTimeout: nothing, clearInterval: nothing, clearImmediate: nothing,
  queueMicrotask: (run: () => void) => void Promise.resolve().then(run).catch(error => reportError(error)),
  reportError: (error: unknown) => log('error')(error),
  performance: { timeOrigin: begin, now: () => Date.now() - begin, mark: nothing, measure: nothing, clearMarks: nothing, clearMeasures: nothing, getEntriesByName: () => [], getEntriesByType: () => [] },
  crypto, structuredClone, atob, btoa, TextDecoder, TextEncoder,
  AbortController, AbortSignal, CustomEvent, DOMException, ErrorEvent, Event, EventTarget, MessageEvent,
  Blob, fetch, File, FormData, Headers, Request, Response, URL, URLSearchParams,

  // React only sends messages when it streams, which Pageside doesn't do.
  MessageChannel: class {
    port1 = {}
    port2 = { postMessage: missing('MessageChannel') }
  },
}

/** Packages can say what they make of these when they are loaded, and first use them in the browser. */
const onlyElsewhere = [
  'BroadcastChannel', 'CompressionStream', 'DecompressionStream', 'EventSource', 'ReadableStream', 'TextDecoderStream', 'TextEncoderStream', 'TransformStream',
  'WebSocket', 'WritableStream',
]

function missing(name: string) {
  return function () {
    throw new Error(`${name} is not available when a page renders on the server.`)
  }
}

for (const [name, value] of [...Object.entries(available), ...onlyElsewhere.map(name => [name, missing(name)] as const)]) {
  if (!(name in globalThis)) Object.defineProperty(globalThis, name, { value, writable: true, configurable: true, enumerable: false })
}
