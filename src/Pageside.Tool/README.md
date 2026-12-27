# Pageside.Tool

Adds and removes npm packages in apps with [Pageside](https://github.com/pageside/pageside#readme), without Node or npm.

```sh
dotnet tool install --global Pageside.Tool
```

Then write this in the folder of the app:

```sh
dotnet pageside add date-fns
dotnet pageside add @types/node --dev
dotnet pageside remove date-fns
```

`add` chooses the latest version, or the one that you write, such as `date-fns@4.4.0`, `date-fns@^4` or `date-fns@next`. It changes
`package.json` and `package-lock.json`, installs the package in `node_modules` and warns when there are known vulnerabilities. If it is
used again for the same package, it changes the version.
