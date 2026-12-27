import { $DEVCOMP, batch, createMemo, createSignal, untrack, type Component, type Context } from 'solid-js'

// The compiler adds calls to these during development. A file that has been saved runs again, and its components then get the
// places of the ones that they had before. What a component shows is a component of its own, so when only the markup has changed,
// the signals stay as they are.

interface About {
  location?: string
  /** Is another one when the code of the component has changed. */
  signature?: string
  /** What the component uses from the rest of the file, and from other files. */
  dependencies?: () => Record<string, unknown>
}

interface File {
  name: string
  /** The code besides the components, when it only has constants and functions. */
  others?: string
  imports?: () => unknown[]
}

interface Known {
  file: File
  about: About
  /** Is what others have imported, and shows the component as it is now. */
  shown: Component<any>
  replace: (component: Component<any>) => void
}

const components = new Map<string, Known>()
const contexts = new Map<string, Context<unknown>>()
let changes: (() => void)[] = []

export const $$registry = (name: string, others?: string, imports?: () => unknown[]): File => ({ name, others, imports })

export function $$component(file: File, id: string, component: Component<any>, about: About = {}) {
  const key = `${file.name} ${id}`
  const known = components.get(key)
  if (!known) {
    const [current, setCurrent] = createSignal(component, { internal: true })
    const shown = show(current, id)
    components.set(key, { file, about, shown, replace: next => setCurrent(() => next) })
    return shown
  }

  // Everything that the component uses has to be there first.
  if (changes.length === 0) queueMicrotask(applyChanges)
  changes.push(() => {
    if (isSame(known, { file, about })) return
    Object.assign(known, { file, about })
    known.replace(component)
  })
  return known.shown
}

export function $$context(file: File, id: string, context: Context<unknown>) {
  const key = `${file.name} ${id}`
  const known = contexts.get(key)
  if (!known) {
    contexts.set(key, context)
    return context
  }

  // The components that are open have what is in this one.
  known.defaultValue = context.defaultValue
  return known
}

/** The plugin calls it to say that a file has changed. */
export function $$refresh() {}

function applyChanges() {
  const all = changes
  changes = []
  try {
    batch(() => all.forEach(change => change()))
  } catch {
    // The server shows what is wrong.
    location.reload()
  }
}

function show(current: () => Component<any>, name: string) {
  const wrapper = (props: any) => {
    // Solid marks what it shows as a component. Others are called like any function.
    if (!($DEVCOMP in current())) return current()(props)
    return createMemo(() => {
      const component = current()
      return untrack(() => component(props))
    }, undefined, { name }) as any
  }
  Object.defineProperty(wrapper, 'name', { value: name })
  return new Proxy(wrapper, {
    get: (_, key) => (key === 'name' ? name : Reflect.get(current(), key)),
    set: (_, key, value) => Reflect.set(current(), key, value),
    has: (_, key) => Reflect.has(current(), key),
  })
}

function isSame(before: Pick<Known, 'file' | 'about'>, after: Pick<Known, 'file' | 'about'>) {
  if (!after.about.signature || before.about.signature !== after.about.signature) return false

  const areSame = (old: unknown[], now: unknown[]) => old.length === now.length && now.every((value, i) => Object.is(old[i], value))
  if (after.file.others !== undefined && before.file.others === after.file.others && areSame(before.file.imports!(), after.file.imports!())) return true

  const values = ({ about }: Pick<Known, 'about'>) => Object.values(about.dependencies?.() ?? {})
  return areSame(values(before), values(after))
}
