// React looks for this when it loads, so it has to be imported before React. Only there during development.
import * as runtime from 'react-refresh/runtime'

runtime.injectIntoGlobalHook(window)

// The compiler adds calls to these for each component. A component is replaced by the one that later gets the same id.
export const register = runtime.register
export const sign = runtime.createSignatureFunctionForTransform

export const refresh = runtime.performReactRefresh
