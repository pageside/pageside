# Pageside.CSharp.Headless

Menus, dialogs, lists and other components without a look of their own, for pages with
[Pageside.CSharp](https://www.nuget.org/packages/Pageside.CSharp). They take care of the keyboard, the focus and what a screen
reader says, and you write the elements and the CSS.

> **Experimental.** All versions are previews, and things can change from one to the next.

```sh
dotnet add package Pageside.CSharp.Headless --prerelease
```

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

All of them are in [Components](https://github.com/pageside/pageside/blob/main/docs/components.md).
