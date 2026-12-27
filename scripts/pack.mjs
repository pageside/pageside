// Makes the packages for NuGet and npm in the folder artifacts: npm run pack -- 0.1.0
import { execFileSync } from 'node:child_process'
import { cpSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs'

const [version] = process.argv.slice(2)
if (!/^\d+\.\d+\.\d+(-[\w.]+)?$/.test(version)) throw new Error('Give the version, such as 0.1.0.')

const run = (command, ...args) => execFileSync(command, args, { stdio: 'inherit', shell: process.platform === 'win32' })
const write = (file, content) => writeFileSync(file, JSON.stringify(content, null, 2) + '\n')

rmSync('artifacts', { recursive: true, force: true })
run('dotnet', 'pack', '--output', 'artifacts', `-p:Version=${version}`)

// In the repo, an app uses the TypeScript files as they are. Node doesn't read TypeScript from a package, so there it is
// JavaScript with types beside it. The others need the types from core, so it goes first.
for (const name of ['core', 'headless', 'react', 'solid']) {
  const [source, target] = [`src/${name}`, `artifacts/npm/${name}`]
  mkdirSync(target, { recursive: true })
  cpSync(`${source}/src`, `${target}/src`, { recursive: true })
  cpSync(`${source}/README.md`, `${target}/README.md`)
  cpSync('LICENSE', `${target}/LICENSE`)

  const { private: _, scripts, devDependencies, ...about } = JSON.parse(readFileSync(`${source}/package.json`, 'utf8'))
  if (about.dependencies?.['@pageside/core']) about.dependencies['@pageside/core'] = version
  write(`${target}/package.json`, {
    ...about,
    version,
    exports: Object.fromEntries(Object.entries(about.exports).map(([path, file]) => {
      const built = file.replace('./src/', './dist/').replace(/\.ts$/, '')
      return [path, { types: `${built}.d.ts`, default: `${built}.js` }]
    })),
    files: ['dist'],
    license: 'MIT',
    repository: { type: 'git', url: 'git+https://github.com/pageside/pageside.git', directory: source },
    publishConfig: { access: 'public' },
  })

  write(`${target}/tsconfig.json`, {
    extends: `../../../${source}/tsconfig.json`,
    compilerOptions: {
      noEmit: false,
      declaration: true,
      rewriteRelativeImportExtensions: true,
      rootDir: 'src',
      outDir: 'dist',
      paths: { '@pageside/core/*': ['../core/dist/*.d.ts'] },
    },
    include: ['src'],
  })
  run('npx', 'tsc', '-p', target)
  if (name === 'headless') {
    for (const file of ['headless.js', 'headless.d.ts']) cpSync(`${source}/src/${file}`, `${target}/dist/${file}`)
  }

  run('npm', 'pack', `./${target}`, '--pack-destination', 'artifacts')
}
