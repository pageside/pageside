// Babel uses these parts of Node, which Pageside's engine doesn't have. Pageside always gives it paths with /.
const parts = path => path.split('/').filter(Boolean)
exports.sep = '/'
exports.basename = (path, end = '') => {
  const name = parts(path).at(-1) ?? ''
  return name.endsWith(end) ? name.slice(0, name.length - end.length) : name
}
exports.dirname = path => path.slice(0, Math.max(path.lastIndexOf('/'), 1))
exports.extname = path => /[^/](\.[^./]*)$/.exec(path)?.[1] ?? ''
exports.isAbsolute = path => path.startsWith('/')
exports.join = (...paths) => paths.join('/')
exports.resolve = (...paths) => paths.reduce((from, path) => (path.startsWith('/') ? path : `${from}/${path}`), '')
exports.relative = (from, to) => (to.startsWith(`${from}/`) ? to.slice(from.length + 1) : to)
