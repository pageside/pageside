# Pages in React

A page is a `.tsx` file under `Pages`. It exports a component as default, which is given the view model.

```tsx
// Pages/Orders/Index.tsx
import type { OrdersIndex } from '../models.ts'
import { Search } from './Search.tsx'

export default function Index({ orders }: OrdersIndex) {
  return (
    <main>
      <h1>Orders</h1>
      <Search orders={orders} />
    </main>
  )
}
```

A `.tsx` file without a default export isn't a page, so components can be in the same folder.

What the file starts with decides where it runs. Without anything, it is only on the server, and the browser gets HTML. With
`'use client'`, it runs in the browser too. [What the browser gets](rendering.md) explains it.

## Types

`Pages/models.ts` has the types of the view models. Pageside writes it from the C# when the app starts in the Development environment,
and when `dotnet watch` changes the app. Check it in, so that it is possible to build without starting the app first.

The types follow the app's own JSON settings, so an enum can become `'new' | 'shipped'`. What only a `JsonConverter` of your own knows
becomes `unknown`. `decimal` and `long` become `number`, which can lose precision.

A page has to take the view model whose `[Page]` has its name. It is an error in the types if it takes another one, or if the page is
missing.

## While you develop

Run `dotnet watch`. The page changes in the browser when you save, and what is filled in stays. When you change something that is only
on the server, the page is loaded again.

An error in a file is shown in the page until it is corrected. Errors in the types don't stop the page. They are written where you ran
`dotnet watch`, and stop `dotnet publish`.

### A linter

You don't need one, but it finds mistakes that are neither errors in the types nor something that Pageside looks for: a hook in an `if`, an
effect that should depend on more, or a list without `key`. [Biome](https://biomejs.dev) does that without Node:

```sh
winget install biomejs.biome   # Windows
brew install biome             # Mac and Linux

biome lint Pages
```

- You can also [download the program](https://github.com/biomejs/biome/releases). Don't take `@biomejs/biome` from npm, since the command in
  that package needs Node.
- Pageside doesn't run it. Add it to your editor, and to what runs when somebody pushes.
- The rules for React are on when `react` is in `package.json`. With Preact, run `biome init` and add
  `"domains": { "react": "recommended" }` to `linter` in `biome.json`.
- It doesn't read `.csjsx`. The build finds what is wrong in those.

## Packages from npm

Pageside fetches packages from npm and builds the pages by itself.

**Pageside doesn't support Vite.** `vite.config.ts` isn't read, and plugins to Vite don't work. Ordinary packages from npm, which the
pages import, do work.

Add and remove packages with `dotnet pageside`, in the folder of the app:

```sh
dotnet tool install --global Pageside.Tool

dotnet pageside add date-fns
dotnet pageside add @types/node --dev
dotnet pageside remove date-fns
```

`add` chooses the latest version, or the one that you write, such as `date-fns@4.4.0`. You can also change `package.json` yourself.
Then the packages are installed when the app starts, and when you save the file while it runs.

```json
"dependencies": { "react": "^19.3.1", "react-dom": "^19.3.1", "date-fns": "^4.4.0" }
```

- The versions that were chosen are in `package-lock.json`. Check it in, so that everyone gets the same ones. `dotnet publish` needs
  it and never changes it. The format is npm's own, so other tools can read it.
- To get a newer version, use `add` again or change it in `package.json`. To get newer versions of everything, remove
  `package-lock.json` and start the app.
- Every package is checked against the hash in the lock file each time it is installed, also when it was downloaded before. The
  scripts in the packages are never run. A package that needs its script, such as one that downloads a program, doesn't work.
- A package can only import files that are in packages. If it tries to import one of the app's own, such as `appsettings.json`, the build
  stops with an error.
- `.npmrc` is read, in the app and in your home folder. `registry`, `@name:registry` and `_authToken` are followed.
- TypeScript is fetched from npm too, the first time. What has been downloaded is kept in the folder `Pageside` in
  `%LOCALAPPDATA%` on Windows, `~/Library/Application Support` on a Mac and `~/.local/share` on Linux.
- `overrides` works when it gives a package a version. Workspaces and packages from git, a folder or an address don't work.

### Packages that need a browser

Pages with `'use client'` are rendered on the server too. Some packages can't even be loaded there, such as Leaflet, Monaco and react-pdf.
Then the page gives an error that says `window is not defined`, and the other pages still work. Use such a package in a file of its own,
and load it when the page is in the browser:

```tsx
// Pages/Stores/Index.tsx
'use client'
import { lazy, Suspense, useEffect, useState } from 'react'

const StoreMap = lazy(() => import('./StoreMap.tsx'))

export default function Index() {
  const [isInBrowser, setIsInBrowser] = useState(false)
  useEffect(() => setIsInBrowser(true), [])
  return isInBrowser ? <Suspense><StoreMap /></Suspense> : <p>The map is loading</p>
}
```

`StoreMap.tsx` imports `react-leaflet` as in its own guide. The browser gets it as a file of its own, so the rest of the page doesn't wait for it.
If a package starts a worker, put the worker's file in `wwwroot` and give the package its address, such as
`pdfjs.GlobalWorkerOptions.workerSrc = '/pdf.worker.min.mjs'` for react-pdf.

### Vulnerabilities

Pageside warns when there are known vulnerabilities in the packages, also in those that other packages need. It asks npm when the app
starts, when it gets other packages, and at `dotnet publish`. npm is told the names and versions of the packages. A package from a
registry of your own in `.npmrc` is only asked about there.

- To get rid of a vulnerability, choose a newer version in `package.json`. If it is another package that needs it, write the newer
  version under `overrides`.
- A warning doesn't stop `dotnet publish`. Write `<WarningsAsErrors>$(WarningsAsErrors);PAGESIDE001</WarningsAsErrors>` in the project
  file if it should.
- `<NoWarn>$(NoWarn);PAGESIDE001</NoWarn>` turns the warnings off at `dotnet publish`.

## Preact instead of React

[Preact](https://preactjs.com) does most of what React does and is much smaller, so the browser gets
[far less JavaScript](rendering.md#what-it-weighs). The pages can stay as they are. Replace `react` and `react-dom` in `package.json`, and keep `@types/react`:

```json
"dependencies": { "preact": "^11.3.0", "preact-render-to-string": "^6.8.4" }
```

What imports `react` then gets Preact, also in packages from npm and in `@pageside/headless/react`. To write for Preact itself, with
`preact/hooks` or `@preact/signals`, add `"jsxImportSource": "preact"` to `compilerOptions` in `tsconfig.json`.

- What is newest in React isn't in Preact, such as `useActionState` and `useOptimistic`. The build stops if a page uses it.
- `<title>`, `<meta>` and `<link>` end up in the head, as in React. In the browser only the title can change.
- When the HTML isn't what a page expects, Preact only says so during development.

## CSS and folders

[Pages](pages.md#css) has the basics about CSS.

- `paths` in `tsconfig.json` gives folders short names, such as `@/`.
- Sass and Less don't work. You can run their own programs beside the app and import the CSS file that they write.

### PostCSS

The app's own CSS files go through [PostCSS](https://postcss.org) when there is a `postcss.config.mjs` beside `package.json`. Follow the
guide of what you want to add, with `dotnet pageside add` in place of `npm install`.

- The file can also end with `.js`, `.cjs`, `.ts`, `.mts` or `.cts`. The plugins can be an object, a list or what a function returns.
- The plugins run in Pageside, so Node isn't needed. They can't write files, start other programs or use the network, and those that are
  programs for one kind of computer don't work.
- Plugins, and CSS in packages, can only read some of the app's own files: CSS, scripts, HTML, images, fonts and `package.json`. What they
  read can end up in the CSS, which everyone can see, so `appsettings.json` isn't among them. If a plugin needs another file, such as one
  with colors, import it in `postcss.config.mjs` and give it to the plugin there.
- An image, a font or another file of the app's own is only copied for the browser when the app itself has its address, in its CSS, its
  classes, its plugins or its settings. If only a package asks for it, the build stops with an error.
- When you save a CSS file, a file that it is made of or `postcss.config.mjs`, the pages are built again.

### Tailwind

This is [Tailwind's own guide for PostCSS](https://tailwindcss.com/docs/installation/using-postcss):

```sh
dotnet pageside add tailwindcss @tailwindcss/postcss postcss
```

```js
// postcss.config.mjs
export default {
  plugins: {
    "@tailwindcss/postcss": {},
  },
};
```

```css
/* Pages/app.css */
@import "tailwindcss";
```

```tsx
// Pages/Orders/Index.tsx
import '../app.css'

export default () => <h1 className="text-2xl font-bold">Orders</h1>
```

- Import the CSS file in each page that uses the classes. A new class gets its CSS when you save.
- The classes are looked for in the `.tsx`, `.ts`, `.jsx`, `.js` and `.html` files of the app. Add others with `@source`, such as
  `@source '../node_modules/flowbite-react'` for a package that has classes, or `@source '../Views'`. When you save a file that only
  `@source` leads to, its new classes come the next time that the pages are built.
- What Tailwind has in CSS works, such as `@theme`, `@utility` and `@apply`. So do plugins, such as `@tailwindcss/typography`,
  `@tailwindcss/forms` and daisyUI. Write `@reference '../app.css';` first in a `*.module.css` that uses `@apply`.
- It is only for pages in React and Preact, and not for those in C#.

## Good to know

- **The server isn't Node.** Pages are rendered by [Pageside's own JavaScript engine](https://github.com/pageside/compiler#pagesideengine).
  `URL`, `TextDecoder`, `crypto.randomUUID()` and most else that packages expect are there. A page is rendered at once, so nothing that
  takes time comes back: timers never go off, and `fetch` gives an error. Get the data in C#.
- **Packages can import parts of Node.** `events`, `util`, `buffer`, `path` and other small ones work. Files, the network and other programs
  don't: `fs` can be imported, but gives an error when it is used. The app's own files can't import any of them.
- **Never put user data in variables outside the components.** They live on between requests and are shared by all visitors.
- `RenderTimeout` stops a page that gets stuck on the server.
- **React stops addresses that start with `javascript:`, and Preact doesn't.** Check links from users yourself if you use Preact.

## Next

- [Components](components.md): menus, dialogs, lists and tables.
- [In production](production.md): new versions, errors that happen in the browser, and Content-Security-Policy.
