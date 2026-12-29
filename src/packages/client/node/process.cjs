// @ts-nocheck
const nothing = () => {}
const output = { isTTY: false, write: () => true, on: nothing }

module.exports = globalThis.process ?? {
  env: { NODE_ENV: process.env.NODE_ENV },
  argv: [],
  execArgv: [],
  // It isn't Node, whoever asks.
  version: '',
  versions: {},
  platform: 'browser',
  arch: '',
  pid: 1,
  stdout: output,
  stderr: output,
  cwd: () => '/',
  nextTick: (run, ...given) => queueMicrotask(() => run(...given)),
  hrtime: Object.assign(() => [Math.floor(Date.now() / 1000), 0], { bigint: () => BigInt(Date.now()) * 1000000n }),
  memoryUsage: () => ({ heapUsed: 0 }),
  uptime: () => performance.now() / 1000,
  emitWarning: nothing,
  on: nothing,
  once: nothing,
  off: nothing,
  emit: nothing,
}
