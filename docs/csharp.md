# Pages in C#

A `.csjsx` file is C# with JSX: where C# can have a value, you can write markup. The file becomes ordinary C# when the app is built.

```csharp
// Pages/Orders/Index.csjsx
public static class Index
{
    public static View Page(OrdersIndex model) =>
        <main>
            <h1>Orders</h1>
            <OrderList orders={model.Orders} />
        </main>;

    static View OrderList(IReadOnlyList<Order> orders) =>
        <ul>{For(() => orders, order => <li>{order.Customer}</li>)}</ul>;
}
```

- **A page** is a class with the same name as the file and a method called `Page`. It takes the view model.
- **A component** is a static method that returns a `View`. Its parameters are what you write as attributes, and a parameter called
  `children` is what is between the tags.
- **Braces** hold C#: `{order.Customer}`, `class={…}`, `{isNew ? <b>New</b> : null}`.
- **`For`** shows something for each item in a list.
- `class:active={condition}` is a class that only applies sometimes.
- **Elements have to be where HTML allows them.** A browser moves a `<div>` out of a `<p>`, so that stops the build, as does a `<tr>`
  that isn't in a `<tbody>`.
- A component can be in any `.csjsx` file. From another class you write `<Shared.Card>`, or `<Card>` with `using static`.

Components from npm don't work here. Use [React](react.md) for pages that need them.

## Text from users

A value in the markup is shown as text, so `{order.Note}` can't add elements or scripts to the page. These are different:

- **Addresses**: a value in `href`, `src`, `action`, `formaction` or `data` that starts with `javascript:` gets `unsafe:` before it, and
  then leads nowhere. What you write in quotes yourself is left as it is. Pageside doesn't check where other addresses lead.
- **`innerHTML` and `srcdoc`** take HTML. If it is from a user, it has to be cleaned first, with
  [HtmlSanitizer](https://www.nuget.org/packages/HtmlSanitizer) for example.
- **`<script>{value}</script>` and `<style>{value}</style>`**: the value can't end the element, but it is still code. Give a script its
  data as JSON, from `JsonSerializer.Serialize`. Text from users shouldn't be in CSS at all.

A [Content-Security-Policy](production.md#content-security-policy) helps if you miss something.

## Making a component interactive

A page is only HTML until you mark something with `[Client]`. [What the browser gets](rendering.md) explains how that works.

In a marked component, signals make it change:

```csharp
[Client]
static View Search(IReadOnlyList<Order> orders)
{
    var text = Signal("");
    var found = Memo(() => orders.Where(o => o.Customer.Contains(text.Value)).ToList());

    return <>
        <input value={text} oninput={e => text.Value = e.Value} />
        <p>{found.Value.Count} orders</p>
    </>;
}
```

- **`Signal`** is a value that can change. What reads `text.Value` in the markup is updated when it does.
- **`Memo`** is worked out from signals, and only again when one of them has changed.
- **`Effect`**, which isn't in the example, runs in the browser when the component is in place, and again when a signal that it read
  has changed. It is for what isn't markup, such as [searching on the server](server.md#waiting-for-an-answer).

The method itself runs once. After that, only what reads a signal runs again. So these keep the first value, and the build warns about
them with `CSJSX005`:

```csharp
var isLong = text.Value.Length > 10;            // Use Memo(() => text.Value.Length > 10), or write it in the markup.
if (text.Value == "") return <p>Type a name</p>;  // Choose in the markup: {text.Value == "" ? <p>…</p> : …}
<Result search={text.Value} />                  // Give it the signal, and read it in the markup of Result.
```

`Signal(text.Value)` is fine, and so is a component that only does that with what it is given. Then the value is what something starts with.

Events are written as in HTML: `onclick`, `oninput`, `onsubmit`. They take a method, or a lambda that gets the event.

`[Client]` must be on a static method that returns a `View`, and what it is given must be data. [What a marked component can be
given](rendering.md#what-a-marked-component-can-be-given) has the details.

## What works in the browser

What isn't marked runs on the server, so all of C# and .NET works. What is marked becomes JavaScript, and there this works:

- `int`, `long`, `double`, `decimal`, dates, enums, text, tuples, lists, `Dictionary` and `HashSet`
- most of LINQ, strings and `Math`, pattern matching, lambdas and local functions
- classes and records of your own that don't inherit from another
- `ToString` and interpolation with formats such as `N2`, `C`, `P1` and `d MMMM yyyy`
- `async` and `await` in events and in `Effect`, with `Task.Delay`, `Task.WhenAll` and `CancellationToken`
- [classes of your own on the server, forms and `HttpClient`](server.md)
- `try` with different `catch` for different exceptions, with `when` too

Text is the same in the browser as on the server, with the server's `CurrentCulture`. Choose the language with
`UseRequestLocalization`.

Anything else stops the build with an error on the line where it is, such as `DateTime.Now`, `Regex` and inheritance.

### Your own JavaScript

If you need something that only exists in JavaScript, mark a static method with `[JavaScript("navigator.language")]`. The server then
runs the C# of the method, which should give the same answer. The method can return a `Task`, and then the page waits for it.

A library can have a JavaScript file of its own, which `[JavaScript]` can then use. Mark the library with
`[assembly: JavaScriptModule("name")]` and embed the file as `name.js`.

## While you develop

Run `dotnet watch`. The page is loaded again when you save, so what is filled in is lost.

## In the editor

### VS Code

The folder [`src/csjsx`](../src/csjsx) has an extension for `.csjsx` files. It gives you colors, suggestions, errors as you type,
hover texts, *Go to Definition*, *Find All References* and *Rename Symbol*, in both the C# code and the markup. The last three work in
both directions, so a name that you change in a `.cs` file changes in the `.csjsx` files too.

You need the .NET 10 SDK, and the C# extension from Microsoft in version 11.9 or later. Then run this in `src/csjsx`:

```sh
npx @vscode/vsce package --skip-license
code --install-extension csjsx-0.0.0.vsix
```

If you only get colors, the status bar says why: hold the pointer over `{}` beside *C# JSX*. There is more in *Output* under
*C# JSX*.

Quick fixes, help with the parameters of a method and formatting don't exist yet.

### Visual Studio

There you only get colors. Copy `csjsx.tmLanguage.json` to `%userprofile%\.vs\Extensions\csjsx\Syntaxes`. Create the folders if they are
missing, and open the file again.

## Next

- [Calling the server](server.md): save something, search, and send a form.
- [Components](components.md): menus, dialogs, lists and tables.
