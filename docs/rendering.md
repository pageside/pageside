# What the browser gets

The server always writes the whole page as HTML. The question is what comes after that: does the browser get any JavaScript, and
for which parts?

**If you do nothing, it gets none.** You mark what should run in the browser, and the rest stays on the server.

| | What you mark | What the browser gets |
| --- | --- | --- |
| **Static** | nothing | HTML and CSS |
| **Hybrid** | one or more components | HTML and CSS, and JavaScript for those components |
| **Interactive** | the page itself | HTML and CSS, and JavaScript for all of the page |

There is no setting for this. What you have marked decides it, page by page.

## What you mark, and how

In C#, put `[Client]` on the method:

```csharp
public static class Index
{
    // Only on the server.
    public static View Page(OrdersIndex model) =>
        <main>
            <h1>{model.Orders.Count} orders</h1>
            <Search orders={model.Orders} />
        </main>;

    // On the server first, and then in the browser too.
    [Client]
    static View Search(IReadOnlyList<Order> orders) { … }
}
```

In React and SolidJS, write `'use client'` at the top of the file. It applies to all components that the file exports, so put them
in a file of their own:

```tsx
// Pages/Orders/Search.tsx
'use client'

import { useState } from 'react'

export function Search({ orders }: { orders: Order[] }) {
  const [text, setText] = useState('')
  …
}
```

The component is still rendered on the server, so its content is there from the start. When its JavaScript has loaded, the browser
takes over the elements that are already there. Such a part of a page is often called an *island*.

For an interactive page, mark the method `Page` in C#, or the file of the page in React and SolidJS.

## Which one to choose

Start without any mark. Add one when you need something that only the browser can do:

- state that changes while the user is on the page (`Signal`, `useState`, `createSignal`)
- something that happens on a click or when the user types (`onclick`, `onClick`, `onInput`)
- the [components](components.md) that open, close and move the focus

Then mark the smallest component that needs it. If almost all of the page does, mark the page instead. A list where every row can be
changed is an example.

Links and ordinary HTML forms need no JavaScript, and neither do `<details>` and `popover`.

## What it weighs

These are the sample apps, with the JavaScript compressed as it is sent. `/orders/3` is static, `/` is hybrid with one search
field, and `/orders` is interactive.

| | C# | SolidJS | React |
| --- | --- | --- | --- |
| Static | 0 kB | 0 kB | 0 kB |
| Hybrid | 15 kB | 11 kB | 70 kB |
| Interactive | 24 kB | 26 kB | 83 kB |

Most of it is the library itself, which comes with the first component that needs it. That is why the step from nothing to
something is the biggest one, above all in React.

If you use [`MapBrowserErrors`](production.md#errors-in-the-browser), pages with JavaScript also get its small script. Static pages don't.

## What a marked component can be given

The page is on the server and the component is in the browser as well, so what the page gives it has to be sent there. That works for
data: text, numbers, dates, lists and objects.

It doesn't work for functions, elements and signals. So a marked component can't have children, or an `onChange` from the page
around it. Put both in the same marked component instead.

In C# it can also be given a class marked `[Server]` and an `HttpClient`, which it needs to [call the server](server.md). Take them as
parameters of `Page`, and pass them on.

**What you give a component can be read by the user**, even if it isn't shown. So give it what it needs, and not a whole object with
things that nobody should see:

| | What is sent |
| --- | --- |
| A static page | nothing but the HTML |
| A marked component in C# | what the component reads of what it is given |
| A marked component in React or SolidJS | all that it is given |
| An interactive page in C# | what the page reads of the view model |
| An interactive page in React or SolidJS | the whole view model |

## A marked component in another

Everything that a marked component uses runs in the browser too, so mark only the outermost one. Inside it, components can be given
anything, as usual.

The same component can be used on both sides. A `Card` without any mark is only HTML on a static page, and becomes JavaScript when a
marked component uses it.

## When something is wrong

The build stops when something would do nothing. An event in a component that isn't marked is one example:

```
Pages/Orders/Index.csjsx(12,34): error CSJSX004: An event needs JavaScript, and the browser gets none for this. Mark the component
with [Client], or the method Page if all of the page needs it.
```

```
Pages/Orders/Index.tsx(8,10): error : 'useState' does nothing here, since this file only runs on the server. Write 'use client' at
the top of the file, or move the component to a file of its own that starts with it.
```

It goes the other way too. In C#, the build stops when a marked component uses something that doesn't exist in the browser. What isn't
marked can use all of .NET.

## Before the JavaScript has loaded

The page can be read right away. What the user does before the JavaScript is there isn't lost in C#: what is typed, clicked and sent
is kept and taken care of when the component is ready. In React and SolidJS, that depends on the library.

If the JavaScript never comes, the page is still there to read, and links and ordinary forms work.

## Next

[Pages](pages.md) is about what all pages have: an address, a title, a language and a look.
