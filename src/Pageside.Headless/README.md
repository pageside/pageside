# Pageside.Headless

Menus, dialogs, lists and other components without a look of their own, for pages in C# and React with
[Pageside](https://www.nuget.org/packages/Pageside). They take care of the keyboard, the focus and what a screen reader says, and you
write the elements and the CSS.

> Things can still change from one version to the next, until version 1.0.

```sh
dotnet add package Pageside.Headless
```

The app also needs the package for its pages: [Pageside.CSharp](https://www.nuget.org/packages/Pageside.CSharp) or
[Pageside.JavaScript](https://www.nuget.org/packages/Pageside.JavaScript). It only gets the part of the components that it can use.

In C#:

```csharp
[Client]
static View More()
{
    var menu = Headless.Menu();
    return <>
        <button {...menu.Button}>More</button>
        <div {...menu.List}>
            <button {...menu.Item()} onclick={Copy}>Copy</button>
            <button {...menu.Item()} onclick={Print}>Print</button>
        </div>
    </>;
}
```

In React:

```tsx
'use client'

import { useMenu } from '@pageside/headless/react'

export function More() {
  const menu = useMenu()
  return (
    <>
      <button {...menu.button}>More</button>
      <div {...menu.list}>
        <button {...menu.item()} onClick={copy}>Copy</button>
        <button {...menu.item()} onClick={print}>Print</button>
      </div>
    </>
  )
}
```

All of them are in [Components](https://github.com/pageside/pageside/blob/main/docs/components.md).

## License

[MIT](https://github.com/pageside/pageside/blob/main/LICENSE). Provided "as is", without warranty of any kind. You use it at your own risk.
