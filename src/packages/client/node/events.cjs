// @ts-nocheck
// Older packages call it as a function.
function EventEmitter() {}

const all = emitter => (Object.hasOwn(emitter, '_events') ? emitter._events : (emitter._events = new Map()))
const add = (emitter, name, run, isFirst) => {
  const before = all(emitter).get(name) ?? []
  all(emitter).set(name, isFirst ? [run, ...before] : [...before, run])
  return emitter
}
const once = (emitter, name, run) => {
  const only = (...given) => (emitter.off(name, only), run.apply(emitter, given))
  return Object.assign(only, { listener: run })
}

Object.assign(EventEmitter.prototype, {
  on(name, run) {
    return add(this, name, run)
  },
  prependListener(name, run) {
    return add(this, name, run, true)
  },
  once(name, run) {
    return this.on(name, once(this, name, run))
  },
  prependOnceListener(name, run) {
    return add(this, name, once(this, name, run), true)
  },
  off(name, run) {
    const before = all(this).get(name) ?? []
    const at = before.findLastIndex(other => other === run || other.listener === run)
    if (at >= 0) all(this).set(name, before.toSpliced(at, 1))
    return this
  },
  emit(name, ...given) {
    const runs = all(this).get(name) ?? []
    if (runs.length === 0 && name === 'error') throw given[0]
    for (const run of runs) run.apply(this, given)
    return runs.length > 0
  },
  removeAllListeners(name) {
    if (name === undefined) all(this).clear()
    else all(this).delete(name)
    return this
  },
  listeners(name) {
    return (all(this).get(name) ?? []).map(run => run.listener ?? run)
  },
  listenerCount(name) {
    return (all(this).get(name) ?? []).length
  },
  eventNames() {
    return [...all(this)].filter(([, runs]) => runs.length > 0).map(([name]) => name)
  },
  setMaxListeners() {
    return this
  },
  getMaxListeners: () => Infinity,
})
EventEmitter.prototype.addListener = EventEmitter.prototype.on
EventEmitter.prototype.removeListener = EventEmitter.prototype.off

module.exports = Object.assign(EventEmitter, {
  EventEmitter,
  defaultMaxListeners: 10,
  once: (emitter, name) => new Promise((resolve, reject) => {
    emitter.once(name, (...given) => resolve(given))
    if (name !== 'error') emitter.once('error', reject)
  }),
})
