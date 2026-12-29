// Gives CSS to PostCSS, with the plugins that the app has in postcss.config.mjs. PostCss.cs has loaded them.

let [settings, processor, result] = []

/** Nothing is ready until all promises are, so what a function became is in __pagesideFinish. */
const answer = run => async (...given) => {
  result = { error: { message: 'The plugins of PostCSS wait for something that never comes.' } }
  try {
    result = await run(...given)
  } catch (error) {
    const { name, message = String(error), reason, file, line, column } = error ?? {}
    result = { error: reason ? { message: reason, file, line, column } : { message: name && name !== 'Error' ? `${name}: ${message}` : message } }
  }
}

globalThis.__pagesideFinish = () => JSON.stringify(result)

/** Reads the settings. Returns the packages that they have the names of. */
globalThis.__pagesideConfigure = answer(async (config, mode) => {
  settings = __pagesideLoaded.get(config)
  settings = settings.default ?? settings
  if (typeof settings === 'function') settings = await settings({ env: mode, mode, cwd: process.cwd(), options: {} })
  const { plugins = [], parser, syntax, stringifier } = settings
  const all = Array.isArray(plugins) ? plugins.filter(Boolean).map(plugin => (Array.isArray(plugin) ? plugin : [plugin])) : Object.entries(plugins)
  settings = { plugins: all.filter(([, options]) => options !== false), others: { parser, syntax, stringifier } }
  return { names: [...settings.plugins.map(([plugin]) => plugin), parser, syntax, stringifier].filter(name => typeof name === 'string') }
})

const named = name => {
  const module = __pagesideRequire(name)
  return module.default ?? module
}

globalThis.__pagesideRun = answer(async (path, css) => {
  processor ??= named('postcss')(settings.plugins.map(([plugin, options]) => {
    if (typeof plugin === 'string') return named(plugin)(options === true || options === null ? undefined : options)
    return options === undefined ? plugin : plugin(options)
  }))
  const others = Object.fromEntries(Object.entries(settings.others).filter(([, value]) => value).map(([key, value]) => [key, typeof value === 'string' ? named(value) : value]))
  const work = processor.process(css, { ...others, from: path, to: path, map: false })
  const { css: made, messages } = await work.catch(error => {
    // Something is wrong in the plugin itself, or it needs a part of Node that isn't there.
    if (error?.name?.endsWith('Error') && error.name !== 'Error' && !error.reason) error.message += ` (in ${work.result?.lastPlugin?.postcssPlugin})`
    throw error
  })
  return {
    css: made,
    files: messages.filter(message => message.type === 'dependency').map(message => message.file),
    hasFolders: messages.some(message => message.type === 'dir-dependency'),
  }
})
