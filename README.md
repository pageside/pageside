# Pageside

Pages for ASP.NET Core, written with components. An endpoint returns a view model, and Pageside turns it into a page.

You write the pages in **C# with JSX** or **React**. All you need is the .NET 10 SDK: there is no Node, npm or Vite to install.

> Things can still change from one version to the next, until version 1.0. The [releases](https://github.com/pageside/pageside/releases)
> say what is different.

## What it looks like

An endpoint gets the data and returns it as a view model. `[Page]` says which page shows it.

```csharp
// Program.cs
app.MapPage("/orders", (OrderStore store) => new OrdersIndex(store.GetOrders()));

[Page("Orders/Index")]
public record OrdersIndex(IReadOnlyList<Order> Orders);
```

The page is a component that is given the view model.

```csharp
// Pages/Orders/Index.csjsx
public static class Index
{
    public static View Page(OrdersIndex model) =>
        <main>
            <h1>Orders</h1>
            <ul>{For(() => model.Orders, order => <li>{order.Customer}</li>)}</ul>
        </main>;
}
```

That is a whole page. The browser gets HTML and CSS, and **no JavaScript**.

When a part of the page should react to the user, you mark that part, and only that part gets JavaScript:

```csharp
[Client]
static View Search(IReadOnlyList<Order> orders)
{
    var text = Signal("");
    return <>
        <input value={text} oninput={e => text.Value = e.Value} />
        <ul>{For(() => orders.Where(o => o.Customer.Contains(text.Value)), order => <li>{order.Customer}</li>)}</ul>
    </>;
}
```

It is the same in React. There, the mark is `'use client'` at the top of the file.

## Get started

This makes an app with a page in C#:

```sh
dotnet new web --name MyApp
cd MyApp
dotnet add package Pageside.CSharp
```

Go on with [Your first page](docs/first-page.md). It takes you from there to a page that is partly interactive, in C# or React.

If you would rather look at something finished, clone this repository and start one of the sample apps:

```sh
dotnet run --project samples/Orders.CSharp
```

| Project | The pages are written in | Address |
| --- | --- | --- |
| `samples/Orders.CSharp` | C# with JSX | http://localhost:5082 |
| `samples/Orders.React` | React | http://localhost:5080 |

They are the same app, and what the pages say is in Swedish.

## Read more

Start here:

1. [Your first page](docs/first-page.md): from an empty app to a page in the browser.
2. [What the browser gets](docs/rendering.md): pages with no JavaScript, some, or all of it, and how to choose.
3. [Pages](docs/pages.md): addresses, titles, icons, languages, CSS and images.

Then what you need for your pages:

- [Pages in C#](docs/csharp.md): signals, what works in the browser, and support in the editor.
- [Calling the server from C#](docs/server.md): methods, forms and APIs.
- [Pages in React](docs/react.md): packages from npm, types, Preact, and what is good to know.
- [Components](docs/components.md): menus, dialogs, lists, tabs and tables without a look of their own.

And when it is time for others to use the app:

- [In production](docs/production.md): new versions, errors that happen in the browser, and Content-Security-Policy.
- [The packages](docs/packages.md): which one does what, and how to move from 0.1.0.

Do you want to change Pageside itself? See [CONTRIBUTING.md](CONTRIBUTING.md) and [How it works](docs/how-it-works.md). Have you
found a vulnerability? See [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE). Provided "as is", without warranty of any kind. You use it at your own risk.
