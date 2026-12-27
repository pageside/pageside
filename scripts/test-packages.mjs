// Runs the browser tests with the packages in artifacts instead of the code in src: npm run test:packages
import { execFileSync } from 'node:child_process'
import { cpSync, globSync, mkdtempSync, readdirSync, readFileSync, realpathSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'

const packages = resolve('artifacts')
const version = readdirSync(packages).map(file => /^Pageside\.V8\.(.+)\.nupkg$/.exec(file)?.[1]).find(Boolean)
if (!version) throw new Error('There are no packages. Make them with: npm run pack -- 0.1.0')

// Outside the repo, so that nothing is found there by mistake.
const app = realpathSync(mkdtempSync(join(tmpdir(), 'pageside-')))
const run = (command, ...args) => execFileSync(command, args, {
  cwd: app,
  stdio: 'inherit',
  shell: process.platform === 'win32',
  // A folder of its own, since NuGet never looks again for a version that it already has.
  env: { ...process.env, NUGET_PACKAGES: join(app, 'packages') },
})
const change = (pattern, edit) => {
  for (const file of globSync(pattern, { cwd: app, exclude: ['**/node_modules'] })) {
    writeFileSync(join(app, file), edit(readFileSync(join(app, file), 'utf8')))
  }
}

try {
  for (const path of ['samples', 'tests/Browser.Tests', 'tests/Csjsx.App', 'Directory.Build.props', 'global.json', 'package.json']) {
    cpSync(path, join(app, path), { recursive: true, filter: file => !/[\\/](bin|obj|dist|node_modules)$/.test(file) })
  }

  change('**/*.csproj', project => project
    .replace(/<ProjectReference Include="[.\\]+src\\[^"]+\\([^"\\]+)\.csproj" \/>/g, `<PackageReference Include="$1" Version="${version}" />`)
    .replace(/<Import Project="[^"]+\\Pageside\.Csjsx\.props" \/>/, project.includes('Pageside.Csjsx.Headless') ? ''
      : `<ItemGroup><PackageReference Include="Pageside.Csjsx" Version="${version}" /></ItemGroup>`))
  change('**/package.json', about => about
    .replace(/"(@pageside\/(\w+))": "\*"/g, `"$1": "file:${packages.replaceAll('\\', '/')}/pageside-$2-${version}.tgz"`)
    .replace(/"src\/\w+",\s*/g, ''))
  // What one package needs of another is not on npm yet when this runs.
  change('package.json', about => {
    const root = JSON.parse(about)
    root.overrides['@pageside/core'] = `file:${packages}/pageside-core-${version}.tgz`
    return JSON.stringify(root)
  })
  writeFileSync(join(app, 'nuget.config'), `<configuration><packageSources>
    <add key="artifacts" value="${packages}" /></packageSources></configuration>`)

  run('npm', 'install', '--no-audit', '--no-fund')
  run('npm', 'run', 'build')
  run('dotnet', 'build', 'tests/Browser.Tests')
  run('dotnet', 'test', '--project', 'tests/Browser.Tests', '--no-build', ...process.argv.slice(2))
} finally {
  rmSync(app, { recursive: true, force: true })
}
