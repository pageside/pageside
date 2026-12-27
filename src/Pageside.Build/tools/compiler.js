// Translates what esbuild can't, with Babel in V8. It becomes one file, compiler.js, the first time it is needed.
import { transformSync } from '@babel/core'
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

globalThis.compile = (code, file, name, kind) => {
  const extension = /\.[^.]+$/.exec(file)[0]
  try {
    const result = transformSync(code, {
      filename: file,
      sourceFileName: file.split('/').at(-1),
      sourceMaps: true,
      babelrc: false,
      configFile: false,
      browserslistConfigFile: false,
      parserOpts: { plugins: [...(/x$/.test(extension) ? ['jsx'] : []), ...(/^\.[cm]?ts/.test(extension) ? ['typescript'] : [])] },
      ...kinds[kind](name),
    })
    return JSON.stringify({ code: result.code, map: JSON.stringify(result.map) })
  } catch (error) {
    if (!error.loc) throw error
    // The message starts with the file, and ends with the place in the code.
    const [text] = error.message.replace(`${file}: `, '').replace(/ \(\d+:\d+\)/, '').split('\n')
    return JSON.stringify({ error: text, line: error.loc.line, column: error.loc.column })
  }
}
