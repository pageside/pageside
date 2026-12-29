// @ts-nocheck
const EventEmitter = require('./events.cjs')

// Packages make classes of their own from these when they are loaded.
function Stream() {}
Object.setPrototypeOf(Stream.prototype, EventEmitter.prototype)
Object.setPrototypeOf(Stream, require('./missing.cjs')('stream'))
module.exports = Object.assign(Stream, { Stream })
