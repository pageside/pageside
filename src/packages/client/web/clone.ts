/** Copies a value with all that is in it, also when something is there twice. */
export function structuredClone(value: unknown) {
  const copies = new Map<object, unknown>()

  function copy(value: any): unknown {
    if (typeof value === 'function' || typeof value === 'symbol') throw new DOMException(`${String(value)} could not be cloned.`, 'DataCloneError')
    if (value === null || typeof value !== 'object') return value
    if (copies.has(value)) return copies.get(value)
    const keep = <T extends object>(made: T) => (copies.set(value, made), made)

    if (Array.isArray(value)) {
      const list = keep(new Array(value.length))
      for (const key of Object.keys(value)) list[key as any] = copy(value[key as any])
      return list
    }
    if (value instanceof Date) return keep(new Date(value))
    if (value instanceof RegExp) return keep(new RegExp(value.source, value.flags))
    if (value instanceof ArrayBuffer) return keep(value.slice(0))
    if (ArrayBuffer.isView(value)) {
      const { buffer, byteOffset, constructor } = value
      const length = (value as Uint8Array).length ?? value.byteLength
      return keep(new (constructor as any)(copy(buffer), byteOffset, length))
    }
    if (value instanceof Map) {
      const map = keep(new Map())
      for (const [key, item] of [...value]) map.set(copy(key), copy(item))
      return map
    }
    if (value instanceof Set) {
      const set = keep(new Set())
      for (const item of [...value]) set.add(copy(item))
      return set
    }
    if (value instanceof Error) {
      const kinds: Record<string, ErrorConstructor> = { EvalError, RangeError, ReferenceError, SyntaxError, TypeError, URIError }
      const error = keep(new (kinds[value.name] ?? Error)(value.message))
      Object.defineProperty(error, 'stack', { value: value.stack, writable: true, configurable: true })
      if ('cause' in value) Object.defineProperty(error, 'cause', { value: copy(value.cause), writable: true, configurable: true })
      return error
    }
    if (value instanceof String || value instanceof Number || value instanceof Boolean) return keep(Object(value.valueOf()))
    if (value instanceof WeakMap || value instanceof WeakSet || value instanceof WeakRef || value instanceof Promise) {
      throw new DOMException(`${String(value)} could not be cloned.`, 'DataCloneError')
    }
    const made: Record<string, unknown> = keep({})
    for (const key of Object.keys(value)) made[key] = copy(value[key])
    return made
  }

  return copy(value)
}
