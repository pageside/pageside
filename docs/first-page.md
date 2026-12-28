# Your first page

You start with an empty app, show a page, and then make a part of it interactive. It takes a few minutes, and all you need is the
.NET 10 SDK.

Choose what you want to write pages in. You can use C# and one of the others in the same app, so the choice isn't final.

- [C# with JSX](#c-with-jsx): the page is C# too, and there are no packages from npm. A good start if you know C# best.
- [React](#react): when you know React, or need components from npm.
- [SolidJS](#solidjs): the same, but with SolidJS.

## C# with JSX

### 1. Make the app

```sh
dotnet new web --name MyApp
cd MyApp
dotnet add package Pageside.CSharp --prerelease
```

### 2. Return a view model

Replace what is in `Program.cs`:

```csharp
using Pageside;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPageside();

var app = builder.Build();
app.UsePageside();
app.MapPage("/", () => new Home("Pageside", DateTime.Now));
app.Run();

[Page("Welcome")]
public record Home(string Name, DateTime Time);
```

The record is the view model: everything that the page needs. `[Page("Welcome")]` says that `Pages/Welcome` shows it.

### 3. Write the page

Make the folder `Pages`, and in it the file `Welcome.csjsx`:

```csharp
public static class Welcome
{
    public static View Page(Home model) =>
        <main>
            <Title>Welcome</Title>
            <h1>Hello from {model.Name}</h1>
            <p>The time on the server was {model.Time.ToString("T")}.</p>
        </main>;
}
```

The class has the same name as the file. Its method `Page` takes the view model and returns what to show.

### 4. Look at it

```sh
dotnet watch
```

The page opens in the browser. Change the text, save, and the page changes too.

Look at the source of the page in the browser. The server has written the HTML, and that is all there is. The only
script is the one that `dotnet watch` adds to load the page again when you save.

### 5. Make a part of it interactive

Add a component to the class, and mark it with `[Client]`:

```csharp
    [Client]
    static View Counter(int start)
    {
        var count = Signal(start);
        return <button onclick={() => count.Value++}>Clicked {count} times</button>;
    }
```

Use it in the page, after the paragraph:

```csharp
            <Counter start={0} />
```

Now the button works. A `Signal` is a value that the page keeps an eye on: when it changes, what shows it changes too.

Only `Counter` has become JavaScript. The rest of the page is still only HTML. If you take away `[Client]`, the build stops and
tells you that the event needs it.

[What the browser gets](rendering.md) has more about this.

## React

### 1. Make the app

```sh
dotnet new web --name MyApp
cd MyApp
dotnet add package Pageside.JavaScript --prerelease
```

### 2. Return a view model

Replace what is in `Program.cs`:

```csharp
using Pageside;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPageside();
builder.Services.AddPagesideJavaScript();

var app = builder.Build();
app.UsePageside();
app.MapPage("/", () => new Home("Pageside", 3));
app.Run();

[Page("Welcome")]
public record Home(string Name, int Start);
```

The record is the view model: everything that the page needs. `[Page("Welcome")]` says that `Pages/Welcome.tsx` shows it.

### 3. Say which packages you need

React comes from npm. Write it in `package.json`, and Pageside fetches it when the app starts:

```json
{
  "dependencies": { "react": "^19.3.1", "react-dom": "^19.3.1" },
  "devDependencies": { "@types/react": "^19.3.4", "@types/react-dom": "^19.3.0" }
}
```

`tsconfig.json` is for the editor and for the check of the types:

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

### 4. Write the page

Make the folder `Pages`, and in it the file `Welcome.tsx`:

```tsx
import type { Home } from './models.ts'

export default function Welcome({ name }: Home) {
  return (
    <main>
      <title>Welcome</title>
      <h1>Hello from {name}</h1>
    </main>
  )
}
```

You don't write `models.ts`. Pageside makes it from the view models in C# when the app starts, so the page knows what it is given.

### 5. Look at it

```sh
dotnet watch
```

The first time takes a while, since the packages are fetched. Then the page is in the browser. Change the text, save, and the page
changes too.

React ran on the server and wrote the HTML. The browser hasn't been given React. The only scripts in the page are those that
load it again when you save, and they are gone when the app is published.

### 6. Make a part of it interactive

Make the file `Pages/Counter.tsx`. It starts with `'use client'`:

```tsx
'use client'

import { useState } from 'react'

export function Counter({ start }: { start: number }) {
  const [count, setCount] = useState(start)
  return <button onClick={() => setCount(count + 1)}>Clicked {count} times</button>
}
```

Use it in the page:

```tsx
import { Counter } from './Counter.tsx'
import type { Home } from './models.ts'

export default function Welcome({ name, start }: Home) {
  return (
    <main>
      <title>Welcome</title>
      <h1>Hello from {name}</h1>
      <Counter start={start} />
    </main>
  )
}
```

Now the browser gets React and `Counter.tsx`, and the button works. `Welcome.tsx` is still only on the server. If you use
`useState` or `onClick` in a file without `'use client'`, the build stops and tells you so.

### 7. Check in the right files

Check in `package-lock.json` and `Pages/models.ts`. Add `node_modules/` to `.gitignore`.

[What the browser gets](rendering.md) has more about `'use client'`, and [Pages in React and SolidJS](react-and-solidjs.md) about
the rest.

## SolidJS

Do as for [React](#react), with these differences. The packages are:

```json
{
  "dependencies": { "solid-js": "^1.9.21", "@solidjs/meta": "^0.29.4" }
}
```

In `tsconfig.json`, write `"jsx": "preserve"` and `"jsxImportSource": "solid-js"` instead of `"jsx": "react-jsx"`.

```tsx
// Pages/Welcome.tsx
import { Title } from '@solidjs/meta'
import { Counter } from './Counter.tsx'
import type { Home } from './models.ts'

export default function Welcome(props: Home) {
  return (
    <main>
      <Title>Welcome</Title>
      <h1>Hello from {props.name}</h1>
      <Counter start={props.start} />
    </main>
  )
}
```

```tsx
// Pages/Counter.tsx
'use client'

import { createSignal } from 'solid-js'

export function Counter(props: { start: number }) {
  const [count, setCount] = createSignal(props.start)
  return <button onClick={() => setCount(count() + 1)}>Clicked {count()} times</button>
}
```

## Next

[What the browser gets](rendering.md) explains when a page needs JavaScript and how much it then gets.
