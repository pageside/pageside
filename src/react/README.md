# @pageside/react

React pages for ASP.NET Core. An endpoint in C# returns a view model, and it becomes a page that is rendered on the server and
then taken over by React in the browser. Node is only needed to build the pages.

```sh
dotnet add package Pageside.V8
npm install @pageside/react react react-dom
npm install -D vite @vitejs/plugin-react typescript @types/react @types/react-dom
```

```csharp
builder.Services.AddPageside();
builder.Services.AddPagesideV8();
// …
app.UsePageside();
app.MapPage("/", () => new CounterModel(1));

[Page("Counter")]
public record CounterModel(int Start);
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

```ts
// vite.config.ts
import { pageside } from '@pageside/react/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({ plugins: [react(), pageside()] })
```

Build the pages with `npx vite build --app`. The types in `models.ts` are made from the view models when the app runs.

More is in the [README on GitHub](https://github.com/pageside/pageside#readme), which is in Swedish.
