declare module 'react-refresh/runtime' {
  export function injectIntoGlobalHook(window: Window): void
  export function register(type: unknown, id: string): void
  export function createSignatureFunctionForTransform(): (type: unknown, key?: string, forceReset?: boolean, hooks?: () => unknown[]) => unknown
  export function performReactRefresh(): unknown
}
