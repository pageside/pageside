// Events, and what stops something that takes time

export class DOMException extends Error {
  readonly code: number
  constructor(message = '', name = 'Error') {
    super(message)
    Object.defineProperty(this, 'name', { value: String(name), configurable: true })
    this.code = { InvalidCharacterError: 5, AbortError: 20, TimeoutError: 23, DataCloneError: 25 }[name] ?? 0
  }
}

export class Event {
  readonly type: string
  readonly bubbles: boolean
  readonly cancelable: boolean
  readonly composed: boolean
  readonly timeStamp = performance.now()
  readonly isTrusted = false
  readonly eventPhase = 0
  target: EventTarget | null = null
  currentTarget: EventTarget | null = null
  defaultPrevented = false
  cancelBubble = false
  /** Whether the rest of those who listen are told. */
  isStopped = false

  constructor(type: string, { bubbles = false, cancelable = false, composed = false }: EventInit = {}) {
    this.type = String(type)
    this.bubbles = Boolean(bubbles)
    this.cancelable = Boolean(cancelable)
    this.composed = Boolean(composed)
  }
  preventDefault() {
    if (this.cancelable) this.defaultPrevented = true
  }
  stopPropagation() {
    this.cancelBubble = true
  }
  stopImmediatePropagation() {
    this.cancelBubble = this.isStopped = true
  }
  composedPath() {
    return this.currentTarget ? [this.currentTarget] : []
  }
}

export class CustomEvent<T = any> extends Event {
  readonly detail: T | null
  constructor(type: string, init: CustomEventInit<T> = {}) {
    super(type, init)
    this.detail = init.detail ?? null
  }
}

export class MessageEvent extends Event {
  readonly data: unknown
  constructor(type: string, init: MessageEventInit = {}) {
    super(type, init)
    this.data = init.data ?? null
  }
}

export class ErrorEvent extends Event {
  readonly message: string
  readonly error: unknown
  constructor(type: string, init: ErrorEventInit = {}) {
    super(type, init)
    this.message = init.message ?? ''
    this.error = init.error
  }
}

type Listener = ((event: Event) => unknown) | { handleEvent(event: Event): unknown }

export class EventTarget {
  #listeners: { type: string; run: Listener; once: boolean; capture: boolean }[] = []

  addEventListener(type: string, run: Listener | null, options: boolean | AddEventListenerOptions = false) {
    const { capture = false, once = false, signal } = typeof options === 'object' && options ? options : { capture: Boolean(options) }
    if (!run || signal?.aborted || this.#listeners.some(l => l.type === type && l.run === run && l.capture === capture)) return
    this.#listeners.push({ type, run, once, capture })
    signal?.addEventListener('abort', () => this.removeEventListener(type, run, { capture }), { once: true })
  }
  removeEventListener(type: string, run: Listener | null, options: boolean | EventListenerOptions = false) {
    const capture = typeof options === 'object' && options ? (options.capture ?? false) : Boolean(options)
    this.#listeners = this.#listeners.filter(l => !(l.type === type && l.run === run && l.capture === capture))
  }
  dispatchEvent(event: Event) {
    event.target = event.currentTarget = this
    for (const listener of this.#listeners.filter(l => l.type === event.type)) {
      if (event.isStopped) break
      if (!this.#listeners.includes(listener)) continue
      if (listener.once) this.#listeners = this.#listeners.filter(l => l !== listener)
      try {
        if (typeof listener.run === 'function') listener.run.call(this, event)
        else listener.run.handleEvent(event)
      } catch (error) {
        // The others are told anyway.
        reportError(error)
      }
    }
    event.currentTarget = null
    return !event.defaultPrevented
  }
}

const isOurs = Symbol()

export class AbortSignal extends EventTarget {
  aborted = false
  reason: any = undefined
  onabort: ((event: Event) => unknown) | null = null

  constructor(key?: symbol) {
    super()
    if (key !== isOurs) throw new TypeError('Illegal constructor')
  }
  throwIfAborted() {
    if (this.aborted) throw this.reason
  }
  static abort(reason?: unknown) {
    const { signal, abort } = control()
    abort(reason)
    return signal
  }
  /** No time passes while a page is rendered. */
  static timeout = (_: number) => new AbortSignal(isOurs)
  static any(signals: Iterable<AbortSignal>) {
    const { signal, abort } = control()
    for (const other of signals) {
      if (other.aborted) abort(other.reason)
      else other.addEventListener('abort', () => abort(other.reason), { once: true })
    }
    return signal
  }
}

function control() {
  const signal = new AbortSignal(isOurs)
  return {
    signal,
    abort(reason: unknown = new DOMException('This operation was aborted', 'AbortError')) {
      if (signal.aborted) return
      signal.aborted = true
      signal.reason = reason
      const event = new Event('abort')
      signal.onabort?.(event)
      signal.dispatchEvent(event)
    },
  }
}

export class AbortController {
  #own = control()
  get signal() {
    return this.#own.signal
  }
  abort(reason?: unknown) {
    this.#own.abort(reason)
  }
}
