// Translates what esbuild can't, with Babel in V8. It becomes one file, compiler.js, the first time it is needed.
import { parseSync, transformSync, traverse, types } from '@babel/core'
import solid from 'babel-preset-solid'
import refresh from 'react-refresh/babel'
import solidRefresh from 'solid-refresh/babel'

// Tells refresh.ts which file it is, and what the file has besides components when that is only constants and functions. If those
// are the same as before, it doesn't matter to a component that they have been made again.
const describe = ({ types: t }) => ({
  visitor: {
    Program: {
      exit(program, { file, opts }) {
        const isCallTo = (node, name) => t.isCallExpression(node) && t.isIdentifier(node.callee) && node.callee.name.startsWith(name)
        const registry = program.node.body.flatMap(node => node.declarations ?? []).find(({ init }) => isCallTo(init, '_$$registry'))
        if (!registry) return

        const isConstant = node =>
          !node || t.isLiteral(node) && !t.isTemplateLiteral(node) || t.isFunction(node) || t.isIdentifier(node)
          || t.isTemplateLiteral(node) && node.expressions.every(isConstant)
          || t.isArrayExpression(node) && node.elements.every(isConstant)
          || t.isObjectExpression(node) && node.properties.every(p => t.isObjectMethod(p) || t.isObjectProperty(p) && isConstant(p.value))
          || t.isUnaryExpression(node) && isConstant(node.argument)
          || t.isBinaryExpression(node) && isConstant(node.left) && isConstant(node.right)
          || (t.isTSAsExpression(node) || t.isTSSatisfiesExpression(node)) && isConstant(node.expression)
          // Such as new Intl.NumberFormat('sv').
          || t.isNewExpression(node) && t.isMemberExpression(node.callee) && t.isIdentifier(node.callee.object, { name: 'Intl' }) && node.arguments.every(isConstant)

        // What the compiler has added has no place in the file.
        const others = program.node.body.filter(node => node.start != null && !t.isImportDeclaration(node)
          && !(t.isExportDefaultDeclaration(node) && t.isIdentifier(node.declaration)))
          .map(node => (t.isExportNamedDeclaration(node) && node.declaration) || node)
          .filter(node => !node.declarations?.some(({ init }) => isCallTo(init, '_$$component')))
        const areConstant = others.every(node => t.isFunctionDeclaration(node) || t.isTypeScript(node)
          || t.isVariableDeclaration(node, { kind: 'const' }) && node.declarations.every(({ init }) => isConstant(init)))

        const isType = path => Boolean(path.findParent(parent => t.isTSType(parent) || t.isTSEntityName(parent.parent) && t.isTSTypeReference(parent.parentPath?.parent)))
        const imports = program.node.body.filter(node => t.isImportDeclaration(node) && node.start != null && node.importKind !== 'type')
          .flatMap(node => node.specifiers).filter(specifier => specifier.importKind !== 'type').map(specifier => specifier.local.name)
          .filter(name => program.scope.getBinding(name)?.referencePaths.some(path => !isType(path)))
        registry.init.arguments = [
          t.stringLiteral(opts.name),
          ...(areConstant ? [
            t.stringLiteral(others.map(({ start, end }) => file.code.slice(start, end)).join('\n')),
            t.arrowFunctionExpression([], t.arrayExpression(imports.map(name => t.identifier(name)))),
          ] : []),
        ]
      },
    },
  },
})

const kinds = {
  // Solid's templates are different in the browser and on the server.
  'solid-browser': () => ({ presets: [[solid, { generate: 'dom', hydratable: true }]] }),
  'solid-server': () => ({ presets: [[solid, { generate: 'ssr', hydratable: true }]] }),
  // Calls to $$component, which replaces what has changed when a page is saved. The server has to have the same components.
  'solid-refresh-browser': name => ({
    plugins: [[solidRefresh, { bundler: 'esm' }], [describe, { name }]],
    presets: [[solid, { generate: 'dom', hydratable: true }]],
  }),
  'solid-refresh-server': () => ({ plugins: [[solidRefresh, { bundler: 'esm' }]], presets: [[solid, { generate: 'ssr', hydratable: true }]] }),
  // Calls to $RefreshReg$ and $RefreshSig$, which tell React what to replace when a page is saved.
  'react-refresh': () => ({ plugins: [[refresh, { skipEnvCheck: true, emitFullSignatures: true }]] }),
}

const optionsFor = file => {
  const extension = /\.[^.]+$/.exec(file)[0]
  return {
    filename: file,
    babelrc: false,
    configFile: false,
    browserslistConfigFile: false,
    parserOpts: { plugins: [...(/x$/.test(extension) ? ['jsx'] : []), ...(/^\.[cm]?ts/.test(extension) ? ['typescript'] : [])] },
  }
}

globalThis.compile = (code, file, name, kind) => {
  try {
    const result = transformSync(code, { ...optionsFor(file), sourceFileName: file.split('/').at(-1), sourceMaps: true, ...kinds[kind](name) })
    return JSON.stringify({ code: result.code, map: JSON.stringify(result.map) })
  } catch (error) {
    if (!error.loc) throw error
    // The message starts with the file, and ends with the place in the code.
    const [text] = error.message.replace(`${file}: `, '').replace(/ \(\d+:\d+\)/, '').split('\n')
    return JSON.stringify({ error: text, line: error.loc.line, column: error.loc.column })
  }
}

/** The names that a file exports, besides types. */
globalThis.exportsOf = (code, file) => {
  const nameOf = node => node.name ?? node.value
  const names = parseSync(code, optionsFor(file)).program.body.flatMap(node => {
    if (types.isExportDefaultDeclaration(node)) return ['default']
    if (!types.isExportNamedDeclaration(node) || node.exportKind === 'type') return []
    return [
      ...node.specifiers.filter(s => s.exportKind !== 'type').map(s => nameOf(s.exported)),
      ...(types.isTypeScript(node.declaration) && !types.isTSEnumDeclaration(node.declaration) ? []
        : Object.keys(types.getBindingIdentifiers(node.declaration ?? [], false, true))),
    ]
  })
  return JSON.stringify(names)
}

/** What only does something in the browser, by what it is imported from. */
const onlyInBrowser = source => ({
  react: /^use(State|Reducer|Effect|LayoutEffect|InsertionEffect|EffectEvent|ImperativeHandle|Transition|Optimistic|ActionState)$/,
  'solid-js': /^(createSignal|createEffect|onMount)$/,
  'solid-js/store': /^create(Store|Mutable)$/,
})[source] ?? (source.startsWith('@pageside/headless/') ? /./ : /(?!)/)

/** Finds what does nothing in a file that only runs on the server. */
globalThis.findDead = (code, file) => {
  const problems = []
  const report = (name, { loc }) => problems.push({ name, line: loc.start.line, column: loc.start.column })
  traverse(parseSync(code, optionsFor(file)), {
    ImportDeclaration({ node, scope }) {
      if (node.importKind === 'type') return
      const isDead = onlyInBrowser(node.source.value)
      for (const specifier of node.specifiers) {
        if (types.isImportSpecifier(specifier)) {
          const name = specifier.imported.name ?? specifier.imported.value
          if (specifier.importKind !== 'type' && isDead.test(name)) report(name, specifier)
          continue
        }
        // Such as React.useState.
        for (const { parent } of scope.getBinding(specifier.local.name)?.referencePaths ?? []) {
          if (types.isMemberExpression(parent, { computed: false }) && isDead.test(parent.property.name)) report(parent.property.name, parent.property)
        }
      }
    },
    JSXOpeningElement({ node }) {
      // Components decide for themselves what they do with what they are given.
      if (!types.isJSXIdentifier(node.name) || !/^[a-z]/.test(node.name.name)) return
      for (const { type, name, value } of node.attributes) {
        if (type !== 'JSXAttribute' || !types.isJSXExpressionContainer(value)) continue
        const text = types.isJSXNamespacedName(name) ? `${name.namespace.name}:${name.name.name}` : name.name
        if (/^on([A-Z]|:|capture:)/.test(text)) report(text, name)
      }
    },
  })
  return JSON.stringify(problems.sort((a, b) => a.line - b.line || a.column - b.column))
}
