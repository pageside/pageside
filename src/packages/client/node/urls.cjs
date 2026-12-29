// @ts-nocheck
// The functions that Node had for addresses before URL

const partsOf = address => /^([a-z][a-z0-9+.-]*:)?(?:\/\/([^/?#]*))?([^?#]*)(\?[^#]*)?(#.*)?$/is.exec(address)

/**
 * @param resolve Makes a path whole.
 * @param isWindows Whether paths can begin with C:.
 */
module.exports = (resolve, isWindows) => ({
  URL,
  URLSearchParams,
  fileURLToPath: address => decodeURIComponent(new URL(String(address)).pathname).replace(isWindows ? /^\// : '', ''),
  pathToFileURL: file => new URL(`file://${isWindows ? '/' : ''}${encodeURI(resolve(file)).replace(/[?#]/g, encodeURIComponent)}`),
  parse(address, withQuery) {
    const [href, protocol = null, place = null, name, search = null, hash = null] = partsOf(address)
    const [, auth = null, host = null] = place === null ? [] : /^(?:([^@]*)@)?(.*)$/.exec(place)
    const query = search?.slice(1) ?? null
    return {
      href, protocol, slashes: place !== null || null, auth, host, hostname: host?.replace(/:\d+$/, '') ?? null, port: /:(\d+)$/.exec(host)?.[1] ?? null,
      pathname: name || null, path: (name || '') + (search ?? '') || null, search, query: withQuery ? Object.fromEntries(new URLSearchParams(query ?? '')) : query, hash,
    }
  },
  format: ({ href, protocol, host, pathname, search, hash }) => href ?? `${protocol ?? ''}${host ? `//${host}` : ''}${pathname ?? ''}${search ?? ''}${hash ?? ''}`,
  resolve: (from, to) => (partsOf(to)[1] ? to : new URL(to, new URL(from, 'none:/')).href.replace(/^none:/, '')),
})
