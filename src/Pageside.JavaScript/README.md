# Pageside.JavaScript

Pages in React for ASP.NET Core. The .NET SDK is all you need: Pageside fetches the packages from npm and builds the pages
by itself, without Node, npm or Vite.

> Things can still change from one version to the next, until version 1.0.

```sh
dotnet add package Pageside.JavaScript
```

```csharp
// Program.cs
builder.Services.AddPageside();
builder.Services.AddPagesideJavaScript();
// …
app.UsePageside();
app.MapPage("/", () => new Home("Pageside", 1));

[Page("Welcome")]
public record Home(string Name, int Start);
```

The page is only on the server. The browser gets HTML:

```tsx
// Pages/Welcome.tsx
import { Counter } from './Counter.tsx'
import type { Home } from './models.ts'

export default function Welcome({ name, start }: Home) {
  return (
    <main>
      <h1>Hello from {name}</h1>
      <Counter start={start} />
    </main>
  )
}
```

What starts with `'use client'` is in the browser too, so this part gets JavaScript:

```tsx
// Pages/Counter.tsx
'use client'

import { useState } from 'react'

export function Counter({ start }: { start: number }) {
  const [count, setCount] = useState(start)
  return <button onClick={() => setCount(count + 1)}>Clicked {count} times</button>
}
```

The app also needs a `package.json` with React, and a `tsconfig.json`. Both are in
[Your first page](https://github.com/pageside/pageside/blob/main/docs/first-page.md#react), which takes you through all of it.

- Pageside doesn't support Vite: `vite.config.ts` isn't read, and plugins to Vite don't work.
- The pages are rendered on the server by [Pageside's own JavaScript engine](https://github.com/pageside/compiler#pagesideengine), which is
  written in C#. It isn't Node: `fetch`, timers and the file system are missing there.

More is in [Pages in React](https://github.com/pageside/pageside/blob/main/docs/react.md). Menus, dialogs and
other components are in [Pageside.Headless](https://www.nuget.org/packages/Pageside.Headless).

## License

[MIT](https://github.com/pageside/pageside/blob/main/LICENSE). Provided "as is", without warranty of any kind. You use it at your own risk.
