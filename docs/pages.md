# Pages

What all pages have in common, whatever they are written in.

## Addresses and view models

`MapPage` is like `MapGet`, except that what it returns becomes a page. All that you know from
[minimal APIs](https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis) works: parameters in the address, services,
`RequireAuthorization()` and so on.

```csharp
app.MapPage("/orders", (OrderStore store) => new OrdersIndex(store.GetOrders()));

app.MapPage("/orders/{id:int}", (OrderStore store, int id) =>
    store.Find(id) is { } order ? (object)new OrdersDetails(order) : Results.NotFound());
```

The view model is a record or a class with `[Page]`, which is the path to the file under `Pages`, without extension:

```csharp
[Page("Orders/Index")]      // Pages/Orders/Index.csjsx or Pages/Orders/Index.tsx
public record OrdersIndex(IReadOnlyList<Order> Orders);
```

- Get all that the page shows in the endpoint. The page can't wait for anything while it is rendered.
- An endpoint can also return a result, such as `Results.NotFound()` or `Results.Redirect("/orders")`.
- `Results.Extensions.Page(model, statusCode: 404)` shows a page with another status code than 200.

## C# and React in the same app

Each page is in C# or in React (or SolidJS), and an app can have both. Add both packages, and write the file that you want:
`.csjsx` or `.tsx`. Nothing else is needed.

- One page is either C# or React. A page in C# can't have a component from React in it, or the other way around.
- An app can't have both React and SolidJS. Pageside looks in `package.json` for which one it is.
- An app with pages in React or SolidJS has V8 in it, and takes about 250 MB when it is published. With pages only in C#, Pageside
  adds less than 1 MB.

## Title, description and icon

You write what search engines and shared links show in the page. In C# the title has an element of its own, and the rest is
ordinary HTML in `<Head>`:

```csharp
<Title>{model.Name}</Title>
<Head>
    <meta name="description" content={model.Summary} />
    <meta property="og:image" content={model.ImageUrl} />
    <link rel="icon" href="/icon.svg" type="image/svg+xml" />
</Head>
```

- Every component on the page can have a `<Head>` of its own, and all of it is included. If there are several `<Title>`, the last
  one counts.
- In a component marked `[Client]`, `<Title>` changes when a signal does. Only the server writes what is in `<Head>`, so it can use
  all of C#, and what is only needed there isn't sent to the browser.
- In React, you write `<title>`, `<meta>` and `<link>` right in the component. In SolidJS, you use `<Title>`, `<Meta>` and `<Link>`
  from `@solidjs/meta`. Write them in what only the server has, unless they should change.
- An icon for all pages needs no element. Put it in `wwwroot/favicon.ico` and call `app.UseStaticFiles()`.

## Language

`lang` on `<html>` is what `UseRequestLocalization` has chosen for the visitor. An app without it says the language with
`AddPageside(options => options.Language = "sv")`. Screen readers and search engines use it. If part of the page is in another
language, set `lang` on that element.

## CSS

In C#, a CSS file with the same name as a `.csjsx` file belongs to it: `Index.css` beside `Index.csjsx`. A page gets the CSS of all the
components that it uses.

In React and SolidJS, you import it:

| | |
| --- | --- |
| `import './Index.css'` | CSS for the page |
| `import styles from './Index.module.css'` | CSS with classes that only apply where they are imported |
| `import url from './logo.svg'` | the address of an image or a font |

CSS never needs JavaScript. It is there from the start, also for the parts of the page that are only on the server.

## Images and other files

Put them in `wwwroot`, write the address, such as `/images/logo.png`, and call `app.UseStaticFiles()`.

## Next

Go on with [pages in C#](csharp.md) or [pages in React and SolidJS](react-and-solidjs.md).
