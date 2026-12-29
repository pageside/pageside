// @ts-nocheck
const inspect = value => (typeof value === 'string' ? value : value instanceof Error ? (value.stack ?? String(value)) : typeof value === 'object' ? JSON.stringify(value) : String(value))
const custom = Symbol.for('nodejs.util.promisify.custom')
const isObject = value => typeof value === 'object' && value !== null

module.exports = {
  TextDecoder: globalThis.TextDecoder,
  TextEncoder: globalThis.TextEncoder,
  callbackify: run => (...given) => {
    const done = given.pop()
    run(...given).then(answer => done(null, answer), done)
  },
  debuglog: () => Object.assign(() => {}, { enabled: false }),
  deprecate: run => run,
  format(first, ...given) {
    const text = typeof first === 'string' ? first.replace(/%[sdifjoOc%]/g, mark => (mark === '%%' ? '%' : given.length === 0 ? mark : mark === '%c' ? (given.shift(), '') : inspect(given.shift()))) : inspect(first)
    return [text, ...given.map(inspect)].join(' ')
  },
  inherits(type, from) {
    type.super_ = from
    Object.setPrototypeOf(type.prototype, from.prototype)
  },
  inspect: Object.assign(inspect, { custom: Symbol.for('nodejs.util.inspect.custom') }),
  promisify: Object.assign(run => run[custom] ?? ((...given) => new Promise((resolve, reject) => run(...given, (error, answer) => (error ? reject(error) : resolve(answer))))), { custom }),
  stripVTControlCharacters: text => text.replace(/\x1b\[[\d;]*[A-Za-z]/g, ''),
  styleText: (_, text) => text,
  types: {
    isAnyArrayBuffer: value => value instanceof ArrayBuffer,
    isArrayBuffer: value => value instanceof ArrayBuffer,
    isArrayBufferView: ArrayBuffer.isView,
    isDate: value => value instanceof Date,
    isMap: value => value instanceof Map,
    isNativeError: value => value instanceof Error,
    isPromise: value => value instanceof Promise,
    isProxy: () => false,
    isRegExp: value => value instanceof RegExp,
    isSet: value => value instanceof Set,
    isTypedArray: value => ArrayBuffer.isView(value) && !(value instanceof DataView),
    isUint8Array: value => value instanceof Uint8Array,
  },
  isArray: Array.isArray,
  isDeepStrictEqual: (a, b) => Object.is(a, b) || (isObject(a) && isObject(b) && Object.getPrototypeOf(a) === Object.getPrototypeOf(b)
    && Object.keys(a).length === Object.keys(b).length && Object.keys(a).every(key => Object.hasOwn(b, key) && module.exports.isDeepStrictEqual(a[key], b[key]))),
}
