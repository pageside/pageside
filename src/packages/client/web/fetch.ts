// What fetch is given and gives. fetch itself never gets anything here, since a page is rendered at once: nobody would wait for it.

import { bytesOf, textOf, viewOf } from './encoding.ts'
import { AbortController } from './events.ts'
import { URL, URLSearchParams } from './url.ts'

export class Headers {
  #list = new Map<string, string[]>()

  constructor(init?: any) {
    const pairs: Iterable<[string, string]> = init?.[Symbol.iterator] ? init : Object.entries(init ?? {})
    for (const [name, value] of pairs) this.append(name, value)
  }
  append(name: string, value: string) {
    this.#list.set(nameOf(name), [...(this.#list.get(nameOf(name)) ?? []), String(value).trim()])
  }
  delete(name: string) {
    this.#list.delete(nameOf(name))
  }
  get(name: string) {
    return this.#list.get(nameOf(name))?.join(', ') ?? null
  }
  getSetCookie() {
    return this.#list.get('set-cookie') ?? []
  }
  has(name: string) {
    return this.#list.has(nameOf(name))
  }
  set(name: string, value: string) {
    this.#list.set(nameOf(name), [String(value).trim()])
  }
  forEach(run: (value: string, name: string, headers: Headers) => void, self?: unknown) {
    for (const [name, value] of this) run.call(self, value, name, this)
  }
  *entries(): Generator<[string, string]> {
    for (const name of [...this.#list.keys()].sort()) {
      for (const value of name === 'set-cookie' ? this.getSetCookie() : [this.get(name)!]) yield [name, value]
    }
  }
  *keys() {
    for (const [name] of this.entries()) yield name
  }
  *values() {
    for (const [, value] of this.entries()) yield value
  }
  [Symbol.iterator]() {
    return this.entries()
  }
  get [Symbol.toStringTag]() {
    return 'Headers'
  }
}

function nameOf(name: unknown) {
  if (!/^[\w!#$%&'*+.^`|~-]+$/.test(String(name))) throw new TypeError(`Invalid header name: '${name}'`)
  return String(name).toLowerCase()
}

type Part = string | ArrayBuffer | ArrayBufferView | Blob

const join = (parts: Uint8Array[]) => {
  const all = new Uint8Array(parts.reduce((sum, part) => sum + part.length, 0))
  parts.reduce((at, part) => (all.set(part, at), at + part.length), 0)
  return all
}

let readBlob: (blob: Blob) => Uint8Array

export class Blob {
  #bytes: Uint8Array
  readonly type: string
  static {
    readBlob = blob => blob.#bytes
  }
  constructor(parts: Iterable<Part> = [], { type = '' }: BlobPropertyBag = {}) {
    this.#bytes = join([...parts].map(part =>
      part instanceof Blob ? part.#bytes : part instanceof ArrayBuffer || ArrayBuffer.isView(part) ? viewOf(part) : bytesOf(String(part))))
    this.type = /^[\x20-\x7e]*$/.test(type) ? String(type).toLowerCase() : ''
  }
  get size() {
    return this.#bytes.length
  }
  slice(start?: number, end?: number, type = '') {
    return new Blob([this.#bytes.slice(start, end)], { type })
  }
  text = async () => textOf(this.#bytes).replace(/^\ufeff/, '')
  bytes = async () => this.#bytes.slice()
  arrayBuffer = async () => this.#bytes.slice().buffer
}

export class File extends Blob {
  readonly name: string
  readonly lastModified: number
  constructor(parts: Iterable<Part>, name: string, options: FilePropertyBag = {}) {
    super(parts, options)
    this.name = String(name)
    this.lastModified = options.lastModified ?? Date.now()
  }
}

type Entry = string | File

export class FormData {
  #list: [string, Entry][] = []

  append(name: string, value: unknown, file?: string) {
    this.#list.push([String(name), entryOf(value, file)])
  }
  delete(name: string) {
    this.#list = this.#list.filter(([n]) => n !== String(name))
  }
  get(name: string) {
    return this.#list.find(([n]) => n === String(name))?.[1] ?? null
  }
  getAll(name: string) {
    return this.#list.filter(([n]) => n === String(name)).map(([, value]) => value)
  }
  has(name: string) {
    return this.#list.some(([n]) => n === String(name))
  }
  set(name: string, value: unknown, file?: string) {
    const at = this.#list.findIndex(([n]) => n === String(name))
    const entry: [string, Entry] = [String(name), entryOf(value, file)]
    if (at < 0) this.#list.push(entry)
    else this.#list = [...this.#list.slice(0, at), entry, ...this.#list.slice(at + 1).filter(([n]) => n !== entry[0])]
  }
  forEach(run: (value: Entry, name: string, data: FormData) => void, self?: unknown) {
    for (const [name, value] of this) run.call(self, value, name, this)
  }
  *entries(): Generator<[string, Entry]> {
    for (const [name, value] of this.#list) yield [name, value]
  }
  *keys() {
    for (const [name] of this.#list) yield name
  }
  *values() {
    for (const [, value] of this.#list) yield value
  }
  [Symbol.iterator]() {
    return this.entries()
  }
  get [Symbol.toStringTag]() {
    return 'FormData'
  }
}

const entryOf = (value: unknown, file?: string): Entry =>
  value instanceof File && file === undefined ? value : value instanceof Blob ? new File([value], file ?? 'blob', { type: value.type }) : String(value)

/** What a request and a response have in common. */
class Body {
  readonly headers: Headers
  #bytes: Uint8Array | null = null
  #data: FormData | null = null
  bodyUsed = false

  constructor(body: unknown, headers: unknown) {
    this.headers = new Headers(headers)
    let type = ''
    if (body instanceof FormData) this.#data = body
    else if (body instanceof Blob) [this.#bytes, type] = [readBlob(body), body.type]
    else if (body instanceof ArrayBuffer || ArrayBuffer.isView(body)) this.#bytes = viewOf(body).slice()
    else if (body !== null && body !== undefined) {
      this.#bytes = bytesOf(String(body))
      type = `${body instanceof URLSearchParams ? 'application/x-www-form-urlencoded' : 'text/plain'};charset=UTF-8`
    }
    if (type && !this.headers.has('content-type')) this.headers.set('content-type', type)
  }
  /** Nothing can be read bit by bit here. */
  get body() {
    return null
  }
  async bytes() {
    if (this.bodyUsed) throw new TypeError('Body is unusable: Body has already been read')
    this.bodyUsed = this.#bytes !== null || this.#data !== null
    if (this.#data) throw new TypeError("A form can't be read as something else when a page is rendered on the server.")
    return this.#bytes ?? new Uint8Array()
  }
  async arrayBuffer() {
    return (await this.bytes()).slice().buffer
  }
  async text() {
    return textOf(await this.bytes()).replace(/^\ufeff/, '')
  }
  async json() {
    return JSON.parse(await this.text())
  }
  async blob() {
    return new Blob([await this.bytes()], { type: this.headers.get('content-type') ?? '' })
  }
  async formData() {
    if (!this.#data) {
      const data = new FormData()
      for (const [name, value] of new URLSearchParams(await this.text())) data.append(name, value)
      return data
    }
    this.bodyUsed = true
    return this.#data
  }
  protected get given(): unknown {
    return this.#data ?? this.#bytes
  }
}

export class Request extends Body {
  readonly url: string
  readonly method: string
  readonly signal: unknown
  readonly mode: string
  readonly credentials: string
  readonly cache: string
  readonly redirect: string
  readonly duplex = 'half'

  constructor(input: string | URL | Request, init: any = {}) {
    const from = input instanceof Request ? input : undefined
    const method = String(init.method ?? from?.method ?? 'GET')
    super(init.body ?? from?.given, init.headers ?? from?.headers)
    // There is no address here for one that is only a path.
    this.url = from?.url ?? new URL(input as string).href
    this.method = /^(get|post|put|delete|head|options)$/i.test(method) ? method.toUpperCase() : method
    this.signal = init.signal ?? from?.signal ?? new AbortController().signal
    this.mode = init.mode ?? from?.mode ?? 'cors'
    this.credentials = init.credentials ?? from?.credentials ?? 'same-origin'
    this.cache = init.cache ?? from?.cache ?? 'default'
    this.redirect = init.redirect ?? from?.redirect ?? 'follow'
    if (/^(GET|HEAD)$/.test(this.method) && this.given) throw new TypeError('Request with GET/HEAD method cannot have body.')
  }
  clone() {
    return new Request(this)
  }
}

export class Response extends Body {
  readonly status: number
  readonly statusText: string
  readonly type: string = 'default'
  readonly url: string = ''
  readonly redirected = false

  constructor(body: unknown = null, { status = 200, statusText = '', headers }: any = {}) {
    if (status !== 0 && !(status >= 200 && status <= 599)) throw new RangeError(`A response can't have the status ${status}.`)
    super(body, headers)
    this.status = Number(status)
    this.statusText = String(statusText)
  }
  get ok() {
    return this.status >= 200 && this.status < 300
  }
  clone() {
    return new Response(this.given, this)
  }
  static error = () => new Response(null, { status: 0 })
  static json = (data: unknown, init: any = {}) => {
    const headers = new Headers(init.headers)
    if (!headers.has('content-type')) headers.set('content-type', 'application/json')
    return new Response(JSON.stringify(data), { ...init, headers })
  }
  static redirect = (url: string | URL, status = 302) => new Response(null, { status, headers: { location: String(url) } })
}

export const fetch = async (input: unknown): Promise<Response> => {
  throw new TypeError(
    `Nothing can be fetched while a page is rendered on the server (${(input as Request)?.url ?? input}). Get it in C# and give it to the page, or fetch it in the browser, in useEffect.`)
}
