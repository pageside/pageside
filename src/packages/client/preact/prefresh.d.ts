declare module '@prefresh/core' {}

interface Signature {
  key?: string
  forceReset?: boolean
}

/** What @prefresh/core adds. */
declare const __PREFRESH__: {
  register(type: unknown, id: string): void
  sign(type: unknown, key?: string, forceReset?: boolean, hooks?: () => unknown[], status?: string): string | undefined
  getSignature(type: unknown): Signature
  computeKey(signature: Signature): string | undefined
  getPendingUpdates(): [before: unknown, after: unknown][]
  flush(): void
  replaceComponent(before: unknown, after: unknown, isReset: boolean): void
}
