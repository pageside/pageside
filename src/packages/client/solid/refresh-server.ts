// The server has nothing to refresh. But it has to have the same components as the browser, or Solid can't find the elements.
export const $$registry = () => undefined
export const $$component = (_registry: unknown, _id: string, component: unknown) => component
export const $$context = (_registry: unknown, _id: string, context: unknown) => context
export function $$refresh() {}
