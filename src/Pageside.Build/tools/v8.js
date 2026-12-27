// What programs for Node or browsers expect to find, and V8 doesn't have. It runs before them.
globalThis.process = { env: {}, argv: [], versions: {}, platform: 'linux', cwd: () => '/' }
globalThis.console = { log() {}, info() {}, debug() {}, warn() {}, error() {} }
globalThis.location = { href: 'file:///' }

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

// Only for addresses that are whole, which is what C# gives them.
globalThis.URL = class {
  constructor(url) {
    const parts = /^([a-z][a-z0-9+.-]*:)(?:\/\/([^/?#]*))?([^?#]*)/i.exec(url)
    if (!parts) throw new TypeError(`Invalid URL: ${url}`)
    this.href = String(url)
    this.protocol = parts[1]
    this.host = this.hostname = parts[2] ?? ''
    this.pathname = parts[3]
    this.search = this.hash = ''
  }
  toString() {
    return this.href
  }
}
