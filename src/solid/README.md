# @pageside/solid

SolidJS pages for ASP.NET Core. An endpoint in C# returns a view model, and it becomes a page that is rendered on the server
and then taken over by Solid in the browser. Node is only needed to build the pages.

```sh
dotnet add package Pageside.V8
npm install @pageside/solid solid-js @solidjs/meta
npm install -D vite typescript
```

```ts
// vite.config.ts
import { pageside } from '@pageside/solid/vite'
import { defineConfig } from 'vite'

export default defineConfig({ plugins: [pageside()] })
```

Build the pages with `npx vite build --app`.

More is in the [README on GitHub](https://github.com/pageside/pageside#readme), which is in Swedish.
