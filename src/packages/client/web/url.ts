// URL and URLSearchParams, as https://url.spec.whatwg.org has them.

import { bytesOf, textOf } from './encoding.ts'

/** Gives a name with other letters than a-z as it is on the network, such as xn--rksmrgs-5wao1o.se. It is empty if it can't be a name. */
declare const __pagesideDomain: (name: string) => string

const ports: Record<string, number | null> = { ftp: 21, file: null, http: 80, https: 443, ws: 80, wss: 443 }
const isSpecial = (scheme: string) => Object.hasOwn(ports, scheme)

// What has to be written as %20 and such, besides control characters and letters outside of ASCII
const inFragment = ' "<>`'
const inQuery = ' "#<>'
const inPath = `${inQuery}?^\`{}`
const inUser = `${inPath}/:;=@[\\]|`
const hex = (byte: number) => `%${byte < 16 ? '0' : ''}${byte.toString(16).toUpperCase()}`

const encode = (text: string, also: string) => /^[\w.-]*$/.test(text) ? text
  : text.replace(/[^]/gu, letter => letter > '\x1f' && letter < '\x7f' && !also.includes(letter) ? letter : [...bytesOf(letter)].map(hex).join(''))

function decode(text: string) {
  if (!text.includes('%')) return text
  const [bytes, decoded] = [bytesOf(text), [] as number[]]
  for (let at = 0; at < bytes.length; at++) {
    const code = bytes[at] === 37 ? String.fromCharCode(...bytes.subarray(at + 1, at + 3)) : ''
    if (/^[\da-f]{2}$/i.test(code)) {
      decoded.push(parseInt(code, 16))
      at += 2
    } else decoded.push(bytes[at]!)
  }
  return textOf(Uint8Array.from(decoded))
}

interface Address {
  scheme: string
  username: string
  password: string
  host: string | null
  port: number | null
  /** One text if it is something like mailto:someone. */
  path: string[] | string
  query: string | null
  fragment: string | null
}

class Invalid extends Error {}

// Hosts

function hostOf(text: string, special: boolean) {
  if (text[0] === '[') {
    if (text.at(-1) !== ']') throw new Invalid()
    return `[${writeIpv6(ipv6Of(text.slice(1, -1)))}]`
  }
  if (!special) {
    if (/[\0\t\n\r #/:<>?@[\\\]^|]/.test(text)) throw new Invalid()
    return encode(text, '')
  }
  const name = decode(text)
  const domain = /^[\0-\x7f]*$/.test(name) && !/(^|\.)xn--/i.test(name) ? name.toLowerCase() : __pagesideDomain(name)
  if (domain === '' || /[\0-\x20#%/:<>?@[\\\]^|\x7f]/.test(domain)) throw new Invalid()
  const last = domain.replace(/\.$/, '').split('.').at(-1)!
  return /^\d+$|^0x[\da-f]*$/i.test(last) ? ipv4Of(domain) : domain
}

function ipv4Of(text: string) {
  const parts = text.replace(/\.$/, '').split('.')
  const numbers = parts.map(part => {
    const [digits, base] = /^0x/i.test(part) ? [part.slice(2), 16] : /^0./.test(part) ? [part.slice(1), 8] : [part, 10]
    if (part === '' || !(base === 16 ? /^[\da-f]*$/i : base === 8 ? /^[0-7]*$/ : /^\d*$/).test(digits)) throw new Invalid()
    return digits === '' ? 0 : parseInt(digits, base)
  })
  const last = numbers.pop()!
  if (numbers.length > 3 || numbers.some(n => n > 255) || last >= 256 ** (4 - numbers.length)) throw new Invalid()
  const address = numbers.reduce((sum, n, i) => sum + n * 256 ** (3 - i), last)
  return [24, 16, 8, 0].map(shift => Math.floor(address / 2 ** shift) % 256).join('.')
}

function ipv6Of(text: string) {
  const halves = text.split('::')
  if (halves.length > 2) throw new Invalid()
  const [before, after = []] = halves.map((half, i) => {
    const parts = half === '' ? [] : half.split(':')
    return parts.flatMap((part, at) => {
      if (/^[\da-f]{1,4}$/i.test(part)) return [parseInt(part, 16)]
      // An IPv4 address can come last.
      const bytes = part.split('.')
      if (at !== parts.length - 1 || i !== halves.length - 1 || bytes.length !== 4 || !bytes.every(b => /^(0|[1-9]\d{0,2})$/.test(b) && Number(b) < 256)) throw new Invalid()
      const [a, b, c, d] = bytes.map(Number)
      return [a! * 256 + b!, c! * 256 + d!]
    })
  }) as [number[], number[]?]
  const missing = 8 - before.length - after.length
  if (halves.length === 1 ? missing !== 0 : missing < 1) throw new Invalid()
  return [...before, ...Array<number>(missing).fill(0), ...after]
}

function writeIpv6(parts: number[]) {
  // The first of the longest rows of zeros is written as ::.
  let [start, length] = [-1, 1]
  for (let at = 0; at < 8; at++) {
    let end = at
    while (parts[end] === 0) end++
    if (end - at > length) [start, length] = [at, end - at]
    at = Math.max(at, end)
  }
  const write = (some: number[]) => some.map(part => part.toString(16)).join(':')
  return start < 0 ? write(parts) : `${write(parts.slice(0, start))}::${write(parts.slice(start + length))}`
}

// Reading

const isDrive = (text: string) => /^[a-z][:|]$/i.test(text)
const startsWithDrive = (text: string) => /^[a-z][:|]([/\\?#]|$)/i.test(text)
const isSingleDot = (part: string) => /^(\.|%2e)$/i.test(part)
const isDoubleDot = (part: string) => /^(\.|%2e){2}$/i.test(part)

function shorten({ scheme, path }: Address) {
  if (typeof path !== 'string' && !(scheme === 'file' && path.length === 1 && /^[a-z]:$/i.test(path[0]!))) path.pop()
}

function readPath(address: Address, text: string) {
  const special = isSpecial(address.scheme)
  const parts = text.split(special ? /[/\\]/ : '/')
  const path = address.path as string[]
  parts.forEach((part, i) => {
    const isLast = i === parts.length - 1
    if (isDoubleDot(part)) {
      shorten(address)
      if (isLast) path.push('')
    } else if (isSingleDot(part)) {
      if (isLast) path.push('')
    } else {
      path.push(address.scheme === 'file' && path.length === 0 && isDrive(part) ? `${part[0]}:` : encode(part, inPath))
    }
  })
}

function readHost(address: Address, text: string) {
  const special = isSpecial(address.scheme)
  const at = text.lastIndexOf('@')
  if (at >= 0) {
    const [, name, password] = /^([^:]*):?([^]*)$/.exec(text.slice(0, at))!
    ;[address.username, address.password] = [encode(name!, inUser), encode(password!, inUser)]
  }
  const rest = text.slice(at + 1)
  const [, host, port] = /^((?:\[[^\]]*\]?|[^:[])*)(?::([^]*))?$/.exec(rest) ?? []
  if (host === undefined || (host === '' && (special || at >= 0 || port !== undefined))) throw new Invalid()
  address.host = host === '' ? '' : hostOf(host, special)
  if (port) address.port = portOf(port, address.scheme)
}

function portOf(text: string, scheme: string) {
  if (!/^\d+$/.test(text) || Number(text) > 65535) throw new Invalid()
  return Number(text) === ports[scheme] ? null : Number(text)
}

const clean = (text: string) => text.replace(/[\t\n\r]/g, '')

function parse(text: string, base?: Address): Address {
  text = clean(text.replace(/^[\0-\x20]+|[\0-\x20]+$/g, ''))
  const [, scheme, afterScheme] = /^([a-z][a-z\d+.-]*):([^]*)$/i.exec(text) ?? []
  const address: Address = { scheme: scheme?.toLowerCase() ?? base?.scheme ?? '', username: '', password: '', host: null, port: null, path: [], query: null, fragment: null }
  let rest = afterScheme ?? text
  const hash = rest.indexOf('#')
  if (hash >= 0) {
    address.fragment = encode(rest.slice(hash + 1), inFragment)
    rest = rest.slice(0, hash)
  }
  const special = isSpecial(address.scheme)
  const mark = rest.indexOf('?')
  if (mark >= 0) {
    address.query = encode(rest.slice(mark + 1), special ? `${inQuery}'` : inQuery)
    rest = rest.slice(0, mark)
  }

  const slashes = /^[/\\]*/.exec(rest)![0]
  const isSame = scheme === undefined || (special && address.scheme === base?.scheme && !/^[/\\]{2}/.test(rest))
  if (scheme === undefined && base === undefined) throw new Invalid()
  if (isSame && base && typeof base.path === 'string') {
    if (scheme !== undefined || rest !== '' || mark >= 0 || hash < 0) throw new Invalid()
    return { ...base, fragment: address.fragment }
  }
  if (address.scheme === 'file') return readFile(address, rest, base?.scheme === 'file' ? base : undefined, mark >= 0)
  if (scheme !== undefined && special && !(isSame && base)) {
    const [, host, path] = /^[/\\]*([^/\\]*)([^]*)$/.exec(rest)!
    readHost(address, host!)
    readPath(address, path!.slice(1))
    return address
  }
  if (isSame && base) {
    if (special ? slashes.length > 1 : slashes.startsWith('//')) {
      const [, host, path] = (special ? /^[/\\]*([^/\\]*)([^]*)$/ : /^\/\/([^/]*)([^]*)$/).exec(rest)!
      readHost(address, host!)
      if (path !== '' || special) readPath(address, path!.slice(1))
      return address
    }
    Object.assign(address, { username: base.username, password: base.password, host: base.host, port: base.port })
    if (rest === '') {
      address.path = [...(base.path as string[])]
      address.query ??= base.query
    } else if (special ? slashes !== '' : rest[0] === '/') {
      readPath(address, rest.slice(1))
    } else {
      address.path = [...(base.path as string[])]
      shorten(address)
      readPath(address, rest)
    }
    return address
  }
  if (rest.startsWith('//')) {
    const [, host, path] = /^\/\/([^/]*)([^]*)$/.exec(rest)!
    readHost(address, host!)
    if (path !== '') readPath(address, path!.slice(1))
  } else if (rest[0] === '/') {
    readPath(address, rest.slice(1))
  } else {
    // The spaces last are only there if something comes after them.
    const path = encode(rest, '')
    address.path = mark >= 0 || hash >= 0 ? path.replace(/ $/, '%20') : path
  }
  return address
}

function readFile(address: Address, rest: string, base: Address | undefined, hasQuery: boolean) {
  address.host = ''
  if (/^[/\\]{2}/.test(rest)) {
    const [, host, path] = /^([^/\\]*)([^]*)$/.exec(rest.slice(2))!
    if (isDrive(host!)) {
      readPath(address, rest.slice(2))
    } else {
      const name = host === '' ? '' : hostOf(host!, true)
      address.host = name === 'localhost' ? '' : name
      readPath(address, path!.slice(1))
    }
  } else if (/^[/\\]/.test(rest)) {
    if (base) {
      address.host = base.host
      if (!startsWithDrive(rest.slice(1)) && /^[a-z]:$/i.test(base.path[0] ?? '')) (address.path as string[]).push(base.path[0]!)
    }
    readPath(address, rest.slice(1))
  } else if (base) {
    address.host = base.host
    address.path = [...(base.path as string[])]
    if (rest === '') {
      if (!hasQuery) address.query = base.query
      return address
    }
    if (startsWithDrive(rest)) address.path = []
    else shorten(address)
    readPath(address, rest)
  } else {
    readPath(address, rest)
  }
  return address
}

const pathOf = ({ path }: Address) => typeof path === 'string' ? path : path.map(part => `/${part}`).join('')

function write(address: Address, withFragment = true) {
  const { scheme, username, password, host, port, path, query, fragment } = address
  const user = username || password ? `${username}${password ? `:${password}` : ''}@` : ''
  // Otherwise what comes after // would be read as a host.
  const start = host !== null ? `//${user}${host}${port === null ? '' : `:${port}`}` : typeof path !== 'string' && path.length > 1 && path[0] === '' ? '/.' : ''
  return `${scheme}:${start}${pathOf(address)}${query === null ? '' : `?${query}`}${withFragment && fragment !== null ? `#${fragment}` : ''}`
}

/** Changes a part of an address, or leaves it as it is if the new part is wrong. */
function change(address: Address, run: (address: Address) => void) {
  const changed = { ...address, path: typeof address.path === 'string' ? address.path : [...address.path] }
  try {
    run(changed)
    Object.assign(address, changed)
  } catch (error) {
    if (!(error instanceof Invalid)) throw error
  }
}

const updates = new WeakMap<URLSearchParams, (query: string) => void>()

export class URL {
  #address: Address
  #params?: URLSearchParams

  constructor(url: string | URL, base?: string | URL) {
    try {
      this.#address = parse(String(url).toWellFormed(), base === undefined ? undefined : parse(String(base).toWellFormed()))
    } catch (error) {
      if (!(error instanceof Invalid)) throw error
      throw Object.assign(new TypeError(`Invalid URL: '${url}'`), { code: 'ERR_INVALID_URL', input: String(url) })
    }
  }

  static canParse = (url: string | URL, base?: string | URL) => URL.parse(url, base) !== null

  static parse(url: string | URL, base?: string | URL): URL | null {
    try {
      return new URL(url, base)
    } catch {
      return null
    }
  }

  /** Nothing can ask for it here, so what it is for isn't kept. */
  static createObjectURL = (_: unknown) => `blob:null/${crypto.randomUUID()}`
  static revokeObjectURL(_: string) {}

  get href() {
    return write(this.#address)
  }
  set href(value) {
    this.#address = new URL(value).#address
    this.#readParams()
  }
  get origin(): string {
    const { scheme, host, port, path } = this.#address
    if (scheme === 'blob') {
      const inner = typeof path === 'string' ? URL.parse(path) : null
      return inner && /^https?:$/.test(inner.protocol) ? inner.origin : 'null'
    }
    return isSpecial(scheme) && scheme !== 'file' ? `${scheme}://${host}${port === null ? '' : `:${port}`}` : 'null'
  }
  get protocol() {
    return `${this.#address.scheme}:`
  }
  set protocol(value) {
    const scheme = /^([a-z][a-z\d+.-]*)(:|$)/i.exec(clean(String(value)))?.[1]?.toLowerCase()
    const { scheme: before, username, password, host, port } = this.#address
    if (!scheme || isSpecial(scheme) !== isSpecial(before) || (scheme === 'file' && (username || password || port !== null)) || (before === 'file' && host === '')) return
    this.#address.scheme = scheme
    if (port === ports[scheme]) this.#address.port = null
  }
  get username() {
    return this.#address.username
  }
  set username(value) {
    if (this.#hasPlace) this.#address.username = encode(String(value), inUser)
  }
  get password() {
    return this.#address.password
  }
  set password(value) {
    if (this.#hasPlace) this.#address.password = encode(String(value), inUser)
  }
  /** Whether it can have a user and a port. */
  get #hasPlace() {
    return Boolean(this.#address.host) && this.#address.scheme !== 'file'
  }
  get host() {
    const { host, port } = this.#address
    return `${host ?? ''}${port === null ? '' : `:${port}`}`
  }
  set host(value) {
    this.#setHost(String(value), true)
  }
  get hostname() {
    return this.#address.host ?? ''
  }
  set hostname(value) {
    this.#setHost(String(value), false)
  }
  #setHost(value: string, withPort: boolean) {
    if (typeof this.#address.path === 'string') return
    change(this.#address, address => {
      const special = isSpecial(address.scheme)
      const [text] = clean(value).split(special ? /[/\\?#]/ : /[/?#]/)
      const [, host, port] = /^((?:\[[^\]]*\]?|[^:[])*)(:[^]*)?$/.exec(text!) ?? []
      if (host === undefined || (port !== undefined && (!withPort || address.scheme === 'file'))) throw new Invalid()
      if (host === '') {
        if (port !== undefined || (special && address.scheme !== 'file') || address.username || address.password || address.port !== null) throw new Invalid()
        address.host = ''
        return
      }
      address.host = hostOf(host, special)
      if (address.scheme === 'file' && address.host === 'localhost') address.host = ''
      const digits = /^:(\d+)/.exec(port ?? '')?.[1]
      if (digits && Number(digits) <= 65535) address.port = portOf(digits, address.scheme)
    })
  }
  get port() {
    return String(this.#address.port ?? '')
  }
  set port(value) {
    if (!this.#hasPlace) return
    const text = clean(String(value))
    if (text === '') this.#address.port = null
    else change(this.#address, address => void (address.port = portOf(/^\d*/.exec(text)![0], address.scheme)))
  }
  get pathname() {
    return pathOf(this.#address)
  }
  set pathname(value) {
    const address = this.#address
    if (typeof address.path === 'string') return
    const text = clean(String(value))
    address.path = []
    if (text !== '' || isSpecial(address.scheme) || address.host === null) readPath(address, text.replace(isSpecial(address.scheme) ? /^[/\\]/ : /^\//, ''))
  }
  get search() {
    return this.#address.query ? `?${this.#address.query}` : ''
  }
  set search(value) {
    const text = clean(String(value).replace(/^\?/, ''))
    this.#address.query = String(value) === '' ? null : encode(text, isSpecial(this.#address.scheme) ? `${inQuery}'` : inQuery)
    this.#readParams()
  }
  get searchParams() {
    if (!this.#params) {
      this.#params = new URLSearchParams(this.search)
      updates.set(this.#params, query => void (this.#address.query = query === '' ? null : query))
    }
    return this.#params
  }
  #readParams() {
    if (!this.#params) return
    const update = updates.get(this.#params)!
    updates.delete(this.#params)
    for (const name of [...this.#params.keys()]) this.#params.delete(name)
    for (const [name, value] of new URLSearchParams(this.search)) this.#params.append(name, value)
    updates.set(this.#params, update)
  }
  get hash() {
    return this.#address.fragment ? `#${this.#address.fragment}` : ''
  }
  set hash(value) {
    this.#address.fragment = String(value) === '' ? null : encode(clean(String(value).replace(/^#/, '')), inFragment)
  }
  toString() {
    return this.href
  }
  toJSON() {
    return this.href
  }
  get [Symbol.toStringTag]() {
    return 'URL'
  }
}

const formEncode = (text: string) => encode(text, '!"#$%&\'()+,/:;<=>?@[\\]^`{|}~').replace(/ /g, '+')
const formDecode = (text: string) => decode(text.replace(/\+/g, ' '))

export class URLSearchParams {
  #list: [string, string][] = []

  constructor(init: any = '') {
    if (init !== null && (typeof init === 'object' || typeof init === 'function')) {
      const pairs: Iterable<any> = init[Symbol.iterator] ? init : Object.entries(init)
      for (const pair of pairs) {
        const [name, value, ...more] = pair
        if (value === undefined && [...pair].length < 2 || more.length > 0) throw new TypeError('Each item has to be a name and a value.')
        this.#list.push([text(name), text(value)])
      }
    } else {
      for (const part of text(init).replace(/^\?/, '').split('&').filter(Boolean)) {
        const [, name, value] = /^([^=]*)=?([^]*)$/.exec(part)!
        this.#list.push([formDecode(name!), formDecode(value!)])
      }
    }
  }

  #changed() {
    updates.get(this)?.(this.toString())
  }
  get size() {
    return this.#list.length
  }
  append(name: string, value: string) {
    this.#list.push([text(name), text(value)])
    this.#changed()
  }
  delete(name: string, value?: string) {
    this.#list = this.#list.filter(([n, v]) => n !== text(name) || (value !== undefined && v !== text(value)))
    this.#changed()
  }
  get(name: string) {
    return this.#list.find(([n]) => n === text(name))?.[1] ?? null
  }
  getAll(name: string) {
    return this.#list.filter(([n]) => n === text(name)).map(([, value]) => value)
  }
  has(name: string, value?: string) {
    return this.#list.some(([n, v]) => n === text(name) && (value === undefined || v === text(value)))
  }
  set(name: string, value: string) {
    const known = this.#list.find(([n]) => n === text(name))
    if (known) {
      known[1] = text(value)
      this.#list = this.#list.filter(pair => pair === known || pair[0] !== known[0])
    } else this.#list.push([text(name), text(value)])
    this.#changed()
  }
  sort() {
    this.#list.sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))
    this.#changed()
  }
  forEach(run: (value: string, name: string, params: URLSearchParams) => void, self?: unknown) {
    for (const [name, value] of this) run.call(self, value, name, this)
  }
  *entries(): Generator<[string, string]> {
    for (let at = 0; at < this.#list.length; at++) yield [...this.#list[at]!]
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
  toString() {
    return this.#list.map(([name, value]) => `${formEncode(name)}=${formEncode(value)}`).join('&')
  }
  get [Symbol.toStringTag]() {
    return 'URLSearchParams'
  }
}

const text = (value: unknown) => String(value).toWellFormed()
