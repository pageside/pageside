// @ts-nocheck
// Paths have / in them on Windows too.

/**
 * @param root The folder that paths begin in when they don't say.
 * @param isWindows Whether they can begin with C:.
 */
module.exports = (root, isWindows) => {
  const clean = path => (isWindows ? String(path).replace(/\\/g, '/') : String(path))
  const rootOf = path => (isWindows ? /^(?:[a-z]:)?\/?/i.exec(path)[0] : path[0] === '/' ? '/' : '')
  const isAbsolute = path => rootOf(clean(path)).endsWith('/')

  function normalize(path) {
    path = clean(path)
    const start = rootOf(path)
    const parts = []
    for (const part of path.slice(start.length).split('/')) {
      if (part === '..' && parts.length > 0 && parts.at(-1) !== '..') parts.pop()
      else if (part === '..' ? !start : part !== '' && part !== '.') parts.push(part)
    }
    return start + parts.join('/') + (parts.length > 0 && path.endsWith('/') ? '/' : '') || '.'
  }

  function resolve(...paths) {
    let path = root
    for (const next of paths.filter(Boolean)) path = isAbsolute(next) ? next : `${path}/${next}`
    path = normalize(path)
    return path === rootOf(path) ? path : path.replace(/\/$/, '')
  }

  const path = {
    sep: '/',
    delimiter: isWindows ? ';' : ':',
    isAbsolute,
    normalize,
    resolve,
    join: (...paths) => normalize(paths.filter(Boolean).join('/')),
    relative(from, to) {
      const [a, b] = [resolve(from).split('/'), resolve(to).split('/')]
      let same = 0
      while (same < a.length && same < b.length && a[same] === b[same]) same++
      return [...a.slice(same).filter(Boolean).map(() => '..'), ...b.slice(same)].join('/')
    },
    dirname(path) {
      path = clean(path).replace(/(?<=[^/])\/+$/, '')
      const [start, end] = [rootOf(path), path.lastIndexOf('/')]
      return end < start.length ? start || '.' : path.slice(0, end)
    },
    basename(path, end = '') {
      const name = clean(path).replace(/\/+$/, '').split('/').at(-1)
      return end !== '' && name !== end && name.endsWith(end) ? name.slice(0, -end.length) : name
    },
    extname: name => /(?<=[^/.][^/]*)\.[^./]*$/.exec(clean(name))?.[0] ?? '',
    parse(name) {
      const [base, ext] = [path.basename(name), path.extname(name)]
      return { root: rootOf(clean(name)), dir: path.dirname(name), base, ext, name: ext ? base.slice(0, -ext.length) : base }
    },
    format: ({ dir, base, name = '', ext = '' }) => (dir ? `${dir}/` : '') + (base ?? name + ext),
    toNamespacedPath: name => name,
  }
  return Object.assign(path, { posix: path, win32: path })
}
