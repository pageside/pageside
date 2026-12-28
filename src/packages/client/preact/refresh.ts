// Keeps track of the components from when they are first shown, so it has to be imported before them. Only there during development.
import '@prefresh/core'

const { register, sign: signWith, getSignature, computeKey, getPendingUpdates, flush, replaceComponent } = __PREFRESH__

// The compiler adds calls to these for each component. A component is replaced by the one that later gets the same id.
export { register }

export function sign() {
  let component: unknown
  let status: string | undefined = 'begin'
  return (type?: unknown, key?: string, forceReset?: boolean, hooks?: () => unknown[]) => {
    component ??= type
    status = signWith(type ?? component, key, forceReset, hooks, status)
    return type
  }
}

export function refresh() {
  const updates = getPendingUpdates()
  flush()
  for (const [before, after] of updates) {
    const [old, saved] = [getSignature(before), getSignature(after)]
    // Without the same hooks, what they remember can't be used.
    replaceComponent(before, after, saved.forceReset === true || old.key !== saved.key || computeKey(old) !== computeKey(saved))
  }
}
