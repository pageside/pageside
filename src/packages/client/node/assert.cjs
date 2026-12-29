// @ts-nocheck
class AssertionError extends Error {
  name = 'AssertionError'
}
const assert = (value, message) => {
  if (!value) throw message instanceof Error ? message : new AssertionError(message ?? 'The assertion is false.')
}
const { isDeepStrictEqual } = require('./util.cjs')
module.exports = Object.assign(assert, {
  AssertionError,
  ok: assert,
  strict: assert,
  fail: message => assert(false, message),
  equal: (a, b, message) => assert(a == b, message),
  notEqual: (a, b, message) => assert(a != b, message),
  strictEqual: (a, b, message) => assert(Object.is(a, b), message),
  notStrictEqual: (a, b, message) => assert(!Object.is(a, b), message),
  deepEqual: (a, b, message) => assert(isDeepStrictEqual(a, b), message),
  deepStrictEqual: (a, b, message) => assert(isDeepStrictEqual(a, b), message),
})
