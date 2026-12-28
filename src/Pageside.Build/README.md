# Pageside.Build

Builds pages in React for ASP.NET Core, without Node, npm or Vite. It is a part of
[Pageside.JavaScript](https://www.nuget.org/packages/Pageside.JavaScript), so add that package instead.

> **Experimental.** All versions are previews, and things can change from one to the next.

It fetches the packages in the app's `package.json` from npm, and writes `package-lock.json` and `node_modules` as npm does. Then
it builds the pages with [Pageside.Compiler](https://www.nuget.org/packages/Pageside.Compiler), and checks the types with TypeScript,
which is fetched from npm the first time. All packages are checked against the hash in the lock file, and their scripts are never
run. It warns when there are known vulnerabilities in them.

`dotnet publish` runs it by itself. More is in [Pages in React](https://github.com/pageside/pageside/blob/main/docs/react.md).
