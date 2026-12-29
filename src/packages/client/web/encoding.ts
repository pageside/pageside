// Texts and bytes

/** UTF-8. Half a letter becomes �. */
export function bytesOf(text: string) {
  const bytes = new Uint8Array(text.length * 3)
  let length = 0
  for (let at = 0; at < text.length; at++) {
    let code = text.charCodeAt(at)
    if (code < 0x80) {
      bytes[length++] = code
      continue
    }
    if (code >= 0xd800 && code < 0xe000) {
      const next = text.charCodeAt(at + 1)
      const isWhole = code < 0xdc00 && next >= 0xdc00 && next < 0xe000
      code = isWhole ? ((code - 0xd800) << 10) + next - 0xdc00 + 0x10000 : 0xfffd
      if (isWhole) at++
    }
    if (code < 0x800) bytes[length++] = 0xc0 | (code >> 6)
    else {
      if (code < 0x10000) bytes[length++] = 0xe0 | (code >> 12)
      else {
        bytes[length++] = 0xf0 | (code >> 18)
        bytes[length++] = 0x80 | ((code >> 12) & 63)
      }
      bytes[length++] = 0x80 | ((code >> 6) & 63)
    }
    bytes[length++] = 0x80 | (code & 63)
  }
  return bytes.slice(0, length)
}

/** Joins pieces of a text, since a function can't be given too much at once. */
function write(length: number, codeAt: (at: number) => number) {
  let text = ''
  for (let at = 0; at < length; at += 4096) {
    text += String.fromCharCode(...Array.from({ length: Math.min(4096, length - at) }, (_, i) => codeAt(at + i)))
  }
  return text
}

/** The text in bytes with UTF-8. What isn't UTF-8 becomes �, or an error. */
export function textOf(bytes: Uint8Array, isFatal = false) {
  const units: number[] = []
  for (let at = 0; at < bytes.length;) {
    const first = bytes[at++]!
    if (first < 0x80) {
      units.push(first)
      continue
    }
    let left = first >= 0xc2 && first < 0xe0 ? 1 : first >= 0xe0 && first < 0xf0 ? 2 : first >= 0xf0 && first < 0xf5 ? 3 : 0
    let code = left === 0 ? -1 : first & (0x3f >> left)
    // The first byte after it says whether it could have been written shorter, or is half a letter.
    let [low, high] = [first === 0xe0 ? 0xa0 : first === 0xf0 ? 0x90 : 0x80, first === 0xed ? 0x9f : first === 0xf4 ? 0x8f : 0xbf]
    for (; left > 0; left--) {
      const next = bytes[at]!
      if (!(next >= low && next <= high)) {
        code = -1
        break
      }
      code = (code << 6) | (next & 63)
      at++
      ;[low, high] = [0x80, 0xbf]
    }
    if (code < 0) {
      if (isFatal) throw Object.assign(new TypeError('The encoded data was not valid for encoding utf-8'), { code: 'ERR_ENCODING_INVALID_ENCODED_DATA' })
      units.push(0xfffd)
    } else if (code < 0x10000) units.push(code)
    else units.push(0xd800 + ((code - 0x10000) >> 10), 0xdc00 + ((code - 0x10000) & 1023))
  }
  return write(units.length, at => units[at]!)
}

/** How many bytes last belong to a letter that isn't whole yet. */
function unfinished(bytes: Uint8Array) {
  for (let back = 1; back <= Math.min(3, bytes.length); back++) {
    const byte = bytes[bytes.length - back]!
    if (byte >= 0xc0) return back < (byte < 0xe0 ? 2 : byte < 0xf0 ? 3 : 4) ? back : 0
    if (byte < 0x80) return 0
  }
  return 0
}

/** The same for UTF-16, where half a pair also waits for the rest. */
function unfinished16(bytes: Uint8Array, high: number) {
  const half = bytes.length % 2
  return half + (bytes.length > half + 1 && bytes[bytes.length - half - 2 + high]! >> 2 === 0xd8 >> 2 ? 2 : 0)
}

/** The text in bytes with UTF-16. What isn't whole last becomes one �, however much of it there is. */
function textOf16(bytes: Uint8Array, high: number) {
  const left = unfinished16(bytes, high)
  return write((bytes.length - left) / 2, at => (bytes[at * 2 + high]! << 8) | bytes[at * 2 + 1 - high]!).toWellFormed() + (left > 0 ? '\ufffd' : '')
}

/** A view of the same bytes. */
export const viewOf = (data: ArrayBuffer | ArrayBufferView) =>
  ArrayBuffer.isView(data) ? new Uint8Array(data.buffer, data.byteOffset, data.byteLength) : new Uint8Array(data)

export class TextEncoder {
  get encoding() {
    return 'utf-8'
  }
  encode(text: unknown = '') {
    return bytesOf(String(text))
  }
  encodeInto(text: string, into: Uint8Array) {
    let [read, written] = [0, 0]
    for (const letter of text) {
      const bytes = bytesOf(letter)
      if (written + bytes.length > into.length) break
      into.set(bytes, written)
      read += letter.length
      written += bytes.length
    }
    return { read, written }
  }
}

const encodings: Record<string, string[]> = {
  'utf-8': ['utf-8', 'utf8', 'unicode-1-1-utf-8'],
  'utf-16le': ['utf-16le', 'utf-16', 'ucs-2', 'unicode'],
  'utf-16be': ['utf-16be'],
  'windows-1252': ['windows-1252', 'latin1', 'iso-8859-1', 'iso8859-1', 'ascii', 'us-ascii', 'l1', 'cp1252'],
}

/** 0x80 to 0x9f in windows-1252. */
const letters = '€\x81‚ƒ„…†‡ˆ‰Š‹Œ\x8dŽ\x8f\x90‘’“”•–—˜™š›œ\x9džŸ'

export class TextDecoder {
  readonly encoding: string
  readonly fatal: boolean
  readonly ignoreBOM: boolean
  #before = new Uint8Array()
  #hasBegun = false

  constructor(label = 'utf-8', { fatal = false, ignoreBOM = false } = {}) {
    const name = String(label).trim().toLowerCase()
    const encoding = Object.keys(encodings).find(e => encodings[e]!.includes(name))
    if (!encoding) throw new RangeError(`The encoding '${label}' isn't there when a page is rendered on the server.`)
    this.encoding = encoding
    this.fatal = Boolean(fatal)
    this.ignoreBOM = Boolean(ignoreBOM)
  }

  decode(data: ArrayBuffer | ArrayBufferView = new Uint8Array(), { stream = false } = {}) {
    let bytes = viewOf(data)
    if (this.#before.length > 0) bytes = Uint8Array.from([...this.#before, ...bytes])
    // Which of the two bytes in UTF-16 that is worth the most
    const high = this.encoding === 'utf-16le' ? 1 : 0
    const kept = !stream || this.encoding === 'windows-1252' ? 0 : this.encoding === 'utf-8' ? unfinished(bytes) : unfinished16(bytes, high)
    this.#before = bytes.slice(bytes.length - kept)
    bytes = bytes.subarray(0, bytes.length - kept)
    let text = this.encoding === 'utf-8' ? textOf(bytes, this.fatal)
      : this.encoding === 'windows-1252' ? write(bytes.length, at => bytes[at]! >= 0x80 && bytes[at]! < 0xa0 ? letters.charCodeAt(bytes[at]! - 0x80) : bytes[at]!)
      : textOf16(bytes, high)
    if (!this.#hasBegun && !this.ignoreBOM && this.encoding !== 'windows-1252') text = text.replace(/^\ufeff/, '')
    this.#hasBegun = stream && (this.#hasBegun || text !== '')
    return text
  }
}

const digits = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/'

const wrong = (what: string) => new DOMException(`The string to be ${what} contains characters that can't be there.`, 'InvalidCharacterError')

export function btoa(text: unknown) {
  const letters = String(text)
  if (/[^\0-\xff]/.test(letters)) throw wrong('encoded')
  let encoded = ''
  for (let at = 0; at < letters.length; at += 3) {
    const [a, b, c] = [letters.charCodeAt(at), letters.charCodeAt(at + 1), letters.charCodeAt(at + 2)] as [number, number, number]
    encoded += digits[a >> 2]! + digits[((a & 3) << 4) | (b >> 4)]
      + (at + 1 < letters.length ? digits[((b & 15) << 2) | (c >> 6)] : '=') + (at + 2 < letters.length ? digits[c & 63] : '=')
  }
  return encoded
}

export function atob(text: unknown) {
  let encoded = String(text).replace(/[\t\n\f\r ]/g, '')
  if (encoded.length % 4 === 0) encoded = encoded.replace(/==?$/, '')
  if (encoded.length % 4 === 1 || /[^A-Za-z\d+/]/.test(encoded)) throw wrong('decoded')
  let [decoded, bits, count] = ['', 0, 0]
  for (const digit of encoded) {
    bits = ((bits << 6) | digits.indexOf(digit)) & 0xffff
    count += 6
    if (count >= 8) decoded += String.fromCharCode((bits >> (count -= 8)) & 255)
  }
  return decoded
}
