// @ts-nocheck
const letters = bytes => {
  let text = ''
  for (let at = 0; at < bytes.length; at += 4096) text += String.fromCharCode(...bytes.subarray(at, at + 4096))
  return text
}
const bytesOf = text => {
  const bytes = new Uint8Array(text.length)
  for (let at = 0; at < text.length; at++) bytes[at] = text.charCodeAt(at)
  return bytes
}
const encodings = {
  utf8: [text => new TextEncoder().encode(text), bytes => new TextDecoder('utf-8', { ignoreBOM: true }).decode(bytes)],
  latin1: [bytesOf, letters],
  ascii: [bytesOf, bytes => letters(bytes.map(byte => byte & 127))],
  hex: [
    text => Uint8Array.from(/^(?:[\da-f]{2})*/i.exec(text)[0].match(/../g) ?? [], byte => parseInt(byte, 16)),
    bytes => Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join(''),
  ],
  base64: [
    text => bytesOf(atob(text.replace(/-/g, '+').replace(/_/g, '/').replace(/[^A-Za-z\d+/]/g, ''))),
    bytes => btoa(letters(bytes)),
  ],
  base64url: [text => encodings.base64[0](text), bytes => encodings.base64[1](bytes).replace(/\+/g, '-').replace(/\//g, '_').replace(/=/g, '')],
  utf16le: [
    text => Uint8Array.from({ length: text.length * 2 }, (_, at) => (text.charCodeAt(at >> 1) >> (at % 2 ? 8 : 0)) & 255),
    bytes => new TextDecoder('utf-16le', { ignoreBOM: true }).decode(bytes),
  ],
}
const nameOf = (encoding = 'utf8') => ({ 'utf-8': 'utf8', binary: 'latin1', ucs2: 'utf16le', 'ucs-2': 'utf16le', 'utf-16le': 'utf16le' })[String(encoding).toLowerCase()] ?? String(encoding).toLowerCase()
const kindOf = encoding => {
  const kind = encodings[nameOf(encoding)]
  if (!kind) throw new TypeError(`Unknown encoding: ${encoding}`)
  return kind
}

class Buffer extends Uint8Array {
  static from(value, encoding, length) {
    if (typeof value === 'string') return new Buffer(kindOf(encoding)[0](value).buffer)
    return value instanceof ArrayBuffer ? new Buffer(value, encoding, length) : super.from(value?.type === 'Buffer' ? value.data : value)
  }
  static alloc = (length, fill = 0) => new Buffer(length).fill(typeof fill === 'string' ? fill.charCodeAt(0) : fill)
  static allocUnsafe = length => new Buffer(length)
  static isBuffer = value => value instanceof Buffer
  static isEncoding = name => Object.hasOwn(encodings, nameOf(name))
  static byteLength = (value, encoding) => (typeof value === 'string' ? kindOf(encoding)[0](value).length : value.byteLength)
  static compare = (a, b) => a.compare(b)
  static concat(list, length = list.reduce((sum, bytes) => sum + bytes.length, 0)) {
    const all = new Buffer(length)
    let at = 0
    for (const bytes of list) {
      all.set(bytes.subarray(0, Math.max(0, length - at)), at)
      at += bytes.length
    }
    return all
  }
  toString(encoding, start = 0, end = this.length) {
    return kindOf(encoding)[1](new Uint8Array(this.buffer, this.byteOffset, this.byteLength).subarray(start, end))
  }
  toJSON() {
    return { type: 'Buffer', data: [...this] }
  }
  equals(other) {
    return this.compare(other) === 0
  }
  compare(other) {
    const at = this.findIndex((byte, i) => byte !== other[i])
    return at >= 0 && at < other.length ? Math.sign(this[at] - other[at]) : Math.sign(this.length - other.length)
  }
  write(text, at = 0) {
    const bytes = Buffer.from(text).subarray(0, this.length - at)
    this.set(bytes, at)
    return bytes.length
  }
  copy(into, at = 0, start = 0, end = this.length) {
    const bytes = this.subarray(start, Math.min(end, start + into.length - at))
    into.set(bytes, at)
    return bytes.length
  }
  // Unlike in other lists of bytes, it is the same bytes.
  slice(start, end) {
    return this.subarray(start, end)
  }
}

module.exports = {
  // engine.ts has one for all on the server.
  Buffer: globalThis.Buffer ?? Buffer,
  Blob: globalThis.Blob, File: globalThis.File, atob: globalThis.atob, btoa: globalThis.btoa,
  kMaxLength: 2 ** 32, constants: { MAX_LENGTH: 2 ** 32 },
}
