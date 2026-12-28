# Pageside.JavaScript

Pages in React and SolidJS for ASP.NET Core. They are rendered on the server and then taken over in the browser. The .NET SDK is all
you need: Pageside fetches the packages from npm and builds the pages by itself, without Node, npm or Vite. Vite isn't supported, so
`vite.config.ts` isn't read and plugins to Vite don't work.

```sh
dotnet new web
dotnet add package Pageside.JavaScript
```

```csharp
// Program.cs
using Pageside;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPageside();
builder.Services.AddPagesideJavaScript();

var app = builder.Build();
app.UsePageside();
app.MapPage("/", () => new CounterModel(1));
app.Run();

[Page("Counter")]
public record CounterModel(int Start);
```

The packages from npm are in `package.json`. Write the ones you want there, or add them with `dotnet pageside add` from
[Pageside.Tool](https://www.nuget.org/packages/Pageside.Tool).

```json
{
  "dependencies": { "react": "^19.3.1", "react-dom": "^19.3.1" },
  "devDependencies": { "@types/react": "^19.3.4", "@types/react-dom": "^19.3.0" }
}
```

The editor and the type check read `tsconfig.json`:

```json
{
  "compilerOptions": {
    "target": "es2023",
    "lib": ["es2024", "dom", "dom.iterable"],
    "module": "esnext",
    "moduleResolution": "bundler",
    "jsx": "react-jsx",
    "types": ["@pageside/client"],
    "strict": true,
    "noEmit": true,
    "allowImportingTsExtensions": true,
    "skipLibCheck": true
  },
  "include": ["Pages"]
}
```

```tsx
// Pages/Counter.tsx
import { useState } from 'react'
import type { CounterModel } from './models.ts'

export default function Counter({ start }: CounterModel) {
  const [count, setCount] = useState(start)
  return <button onClick={() => setCount(count + 1)}>Clicked {count} times</button>
}
```

Run `dotnet watch`. The page changes in the browser when you save. The types in `models.ts` are made from the view models when the
app starts. `dotnet publish` builds the pages and puts them with the app.

Check in `package-lock.json` and `models.ts`, and add `node_modules/` to `.gitignore`.

## SolidJS

The C# is the same. These are the packages:

```json
{
  "dependencies": { "solid-js": "^1.9.21", "@solidjs/meta": "^0.29.4" }
}
```

In `tsconfig.json`, write `"jsx": "preserve"` and `"jsxImportSource": "solid-js"` instead of `"jsx": "react-jsx"`.

```tsx
// Pages/Counter.tsx
import { createSignal } from 'solid-js'
import type { CounterModel } from './models.ts'

export default function Counter(props: CounterModel) {
  const [count, setCount] = createSignal(props.start)
  return <button onClick={() => setCount(count() + 1)}>Clicked {count()} times</button>
}
```

More is in the [README on GitHub](https://github.com/pageside/pageside#readme).
