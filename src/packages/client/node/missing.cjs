// @ts-nocheck
// A part of Node that only is there so that packages can be loaded. It is an error first when they use it. NodeParts.cs gives each
// part a module of its own.

const parts = {}

module.exports = name => {
  const known = {}
  return (parts[name] ??= Object.create(new Proxy({}, {
    // Tools ask for these to see what kind of module it is.
    get: (_, key) => typeof key === 'symbol' || ['__esModule', 'then', 'toJSON'].includes(key) ? undefined : (known[key] ??= function () {
      throw new Error(`${key} in ${name} is something in Node that Pageside doesn't have.`)
    }),
  })))
}
