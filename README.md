# Pageside

A framework for pages in React, SolidJS or C# on ASP.NET Core. C# owns the routing and the data, and the components own
everything you see. An endpoint returns a view model, and Pageside turns it into a page that is rendered on the server and then
taken over in the browser.

The packages are on [NuGet](https://www.nuget.org/packages/Pageside). This is an early version, so things can still change
from one version to the next.

```csharp
[Page("Orders/Index")]
public record OrdersIndex(IReadOnlyList<OrderRow> Orders);

app.MapPage("/orders", (OrderStore store) => new OrdersIndex(store.GetOrders()));
```

The types in `models.ts` are made from the view models when the app runs.

```tsx
// Pages/Orders/Index.tsx
import type { OrdersIndex } from '../models.ts'

export default function Index({ orders }: OrdersIndex) {
  const [filter, setFilter] = useState('')
  …
}
```

With csjsx you write the page in C# too, with JSX:

```csharp
// Pages/Orders/Index.csjsx
public static class Index
{
    public static View Page(OrdersIndex model)
    {
        var filter = Signal("");
        return <main>
            <input value={filter} oninput={e => filter.Value = e.Value} />
            …
        </main>;
    }
}
```

## Getting started

The .NET 10 SDK is all you need. Pageside fetches packages from npm and builds the pages by itself, without Node, npm or Vite.

**Pageside doesn't support Vite.** `vite.config.ts` isn't read, and plugins to Vite don't work. Ordinary packages from npm, which the
pages import, do work.

```sh
dotnet run --project samples/Orders.React
```

The same app comes with three kinds of pages. Change the project in the command to start another one. What the pages say is in
Swedish.

| Project | The pages are written in | Address |
| --- | --- | --- |
| `samples/Orders.React` | React | http://localhost:5080/orders |
| `samples/Orders.Solid` | SolidJS | http://localhost:5081/orders |
| `samples/Orders.CSharp` | C# with JSX | http://localhost:5082/orders |

### In your own app

Start with an empty app, `dotnet new web`, and add the package for your pages.

| The pages are written in | Package |
| --- | --- |
| [C# with JSX](src/Pageside.CSharp/README.md) | `Pageside.CSharp` |
| [React](src/Pageside.JavaScript/README.md) | `Pageside.JavaScript` |
| [SolidJS](src/Pageside.JavaScript/README.md#solidjs) | `Pageside.JavaScript` |

Each link shows what goes in `Program.cs`, and a first page.

### While you develop

The page changes in the browser when you save.

Run `dotnet watch --project samples/Orders.React`, or another project.

- **React:** what is filled in stays when you save.
- **SolidJS:** what is filled in stays when you change what a component shows. A component with other changes starts from the
  beginning, and the rest of the page stays as it is.
- **C#:** the page is loaded again, so what is filled in is lost.

In React and SolidJS, an error in a file is shown in the page until it is corrected. Errors in the types don't stop the page. They
are written where you ran `dotnet watch`, and stop `dotnet publish`.

### Packages from npm

Add and remove packages with `dotnet pageside`, in the folder of the app:

```sh
dotnet tool install --global Pageside.Tool

dotnet pageside add date-fns
dotnet pageside add @types/node --dev
dotnet pageside remove date-fns
```

`add` chooses the latest version, or the one that you write, such as `date-fns@4.4.0`. You can also change `package.json` yourself.
Then the packages are installed when the app starts, and when you save the file while it runs.

```json
"dependencies": { "react": "^19.3.1", "react-dom": "^19.3.1", "date-fns": "^4.4.0" }
```

- The versions that were chosen are in `package-lock.json`. Check it in, so that everyone gets the same ones. `dotnet publish` needs
  it and never changes it. The format is npm's own, so other tools can read it.
- To get a newer version, use `add` again or change it in `package.json`. To get newer versions of everything, remove
  `package-lock.json` and start the app.
- Every package is checked against the hash in the lock file, and the scripts in the packages are never run. A package that needs
  its script, such as one that downloads a program, doesn't work.
- `.npmrc` is read, in the app and in your home folder. `registry`, `@name:registry` and `_authToken` are followed.
- esbuild and TypeScript are fetched from npm too, the first time. What has been downloaded is kept in the folder `Pageside` in
  `%LOCALAPPDATA%` on Windows, `~/Library/Application Support` on a Mac and `~/.local/share` on Linux.
- `overrides` works when it gives a package a version. Workspaces and packages from git, a folder or an address don't work.

Pageside warns when there are known vulnerabilities in the packages, also in those that other packages need. It asks npm when the app
starts, when it gets other packages, and at `dotnet publish`. npm is told the names and versions of the packages. A package from a
registry of your own in `.npmrc` is only asked about there.

- To get rid of a vulnerability, choose a newer version in `package.json`. If it is another package that needs it, write the newer
  version under `overrides`.
- A warning doesn't stop `dotnet publish`. Write `<WarningsAsErrors>$(WarningsAsErrors);PAGESIDE001</WarningsAsErrors>` in the project
  file if it should.
- `<NoWarn>$(NoWarn);PAGESIDE001</NoWarn>` turns the warnings off at `dotnet publish`.

### CSS, images and other files

| | |
| --- | --- |
| `import './Index.css'` | CSS for the page |
| `import styles from './Index.module.css'` | CSS with classes that only apply where they are imported |
| `import url from './logo.svg'` | the address of an image or a font |

- What is in `wwwroot` needs no import. Write its address, such as `/images/logo.png`, and call `app.UseStaticFiles()`.
- `paths` in `tsconfig.json` gives folders short names, such as `@/`.
- Packages that take part in the build don't work, such as Tailwind, Sass, Less and PostCSS. You can run their own programs beside
  the app and import the CSS file that they write.

### In the editor

The folder `src/csjsx` has an extension to VS Code for `.csjsx` files. It gives you colors, suggestions, errors as you type, hover
texts, *Go to Definition*, *Find All References* and *Rename Symbol*, in both the C# code and the markup. The last three work in
both directions, so a name that you change in a `.cs` file changes in the `.csjsx` files too.

You need the .NET 10 SDK, and the C# extension from Microsoft in version 11.9 or later. Then run this in `src/csjsx`:

```sh
npx @vscode/vsce package --skip-license
code --install-extension csjsx-0.0.0.vsix
```

If you only get colors, the status bar says why: hold the pointer over `{}` beside *C# JSX*. There is more in *Output* under
*C# JSX*.

Quick fixes, help with the parameters of a method and formatting don't exist yet.

In Visual Studio you only get colors. Copy `csjsx.tmLanguage.json` to `%userprofile%\.vs\Extensions\csjsx\Syntaxes`. Create the
folders if they are missing, and open the file again.

## Headless components

The Headless library has the hard parts of common components: the keyboard, the focus and what screen readers need. You write the
markup and the CSS yourself. It is the same library in React, SolidJS and C#, and in csjsx the server writes the HTML without
JavaScript.

Each component is an object with attributes and events for its parts, which you spread on your own elements.

```tsx
// React
import { useMenu } from '@pageside/headless/react'

const menu = useMenu()
<button {...menu.button}>More</button>
<div {...menu.list}>
  <button {...menu.item()} onClick={copy}>Copy</button>
  <button {...menu.item()} onClick={print}>Print</button>
</div>
```

```csharp
// csjsx
var menu = Headless.Menu();
<button {...menu.Button}>More</button>
<div {...menu.List}>
    <button {...menu.Item()} onclick={Copy}>Copy</button>
    <button {...menu.Item()} onclick={Print}>Print</button>
</div>
```

In SolidJS the function is called `createMenu` and is in `@pageside/headless/solid`. The rest is the same.

| Component | Parts | For |
| --- | --- | --- |
| `Menu` | `button`, `list`, `item()` | a button with things to do |
| `Listbox` | `label`, `button`, `list`, `option(value)` | choosing a value from a list, like `<select>` |
| `Combobox` | `label`, `input`, `button`, `list`, `option(value)` | searching among values. Show the ones that match `query` |
| `Dialog` | `openButton`, `element`, `title`, `description`, `closeButton` | a dialog, or a question with `isAlert` |
| `Popover` | `button`, `panel` | something that opens beside a button |
| `Tooltip` | `trigger`, `tip` | a short explanation |
| `Tabs` | `list`, `tab(value)`, `panel(value)` | tabs |
| `Disclosure` | `button`, `panel` | showing and hiding something in the page |
| `Sorting` | `header(column)`, `button(column)` | headers that sort a table |
| `Editable` | `button`, `input` | a text that turns into a field when you want to change it |

In C#, the parts start with a capital letter. All sample apps show the components on `/components`, except the last two, which are
in the list of orders on `/orders`.

The component itself keeps track of whether it is open and what is chosen. If you want to own that, pass it in:

| | Open | Chosen value |
| --- | --- | --- |
| React | `useDialog({ isOpen, onOpenChange })` | `useListbox({ value, onChange })` |
| SolidJS | `createDialog({ isOpen, onOpenChange })` | `createListbox({ value, onChange })` |
| csjsx | `Headless.Dialog(isOpen)`, a `Signal<bool>` | `Headless.Listbox(value)`, a `Signal<string?>` |

In SolidJS, `isOpen` and `value` are functions, as you get from `createSignal`. With `open()`, `close()` and `isOpen` you control
the component from other code.

The CSS goes by the attributes, such as `[role='menuitem']:focus`, `[aria-selected='true']`, and `[data-active]` for the option
that Enter chooses in a combobox. Place what opens beside its button like this:

```css
[popover] {
  inset: auto;
  margin: 4px 0;
  position-area: bottom span-right;
}
:popover-open { position-try-fallbacks: flip-block; }
```

Write `position-try-fallbacks` and `anchor-size()` under `:popover-open`, as above. If they also apply to what is closed, Safari
doesn't show the page until all JavaScript has loaded.

### Tables

You write a table as an ordinary `<table>`. `Sorting` keeps track of the column and the direction, and you sort the list.

```tsx
const sorting = useSorting({
  defaultValue: { column: 'placed', isDescending: false },
  onChange: ({ column, isDescending }) => setOrders(sort(orders, column, isDescending)),
})
<th {...sorting.header('placed')}><button {...sorting.button('placed')}>Placed</button></th>
```

`Editable` shows a button with the text, or a field while it is being changed. Enter saves, and so does moving on with Tab or a
click. Escape undoes. What happens to the value is up to you, in `onSave`. In the sample, the csjsx page saves on the server. In
React and SolidJS only the page changes, so everything is back as it was when it is reloaded.

```tsx
const total = useEditable({ value: String(order.total), onSave: text => save({ ...order, total: Number(text) }) })
<td>
  {total.isEditing
    ? <input {...total.input} type="number" min="0" step="0.01" required aria-label="Total" />
    : <button {...total.button}>{order.total} kr</button>}
</td>
```

```csharp
// csjsx
var sorting = Headless.Sorting("placed", onChange: (column, isDescending) =>
    orders.Value = Sort(orders.Value, column, isDescending));
var total = Headless.Editable(
    () => order.Total.Value.ToString(CultureInfo.InvariantCulture),
    text => Save(order, decimal.Parse(text, CultureInfo.InvariantCulture)));
```

- The field's own rules, such as `required` and `min`, apply. What isn't valid is not saved, and the field stays until it is
  corrected or undone.
- Give the field a name with `aria-label`, and write something on the button even when the value is empty.
- Sort in `onChange`, and the rows stay where they are while somebody changes them. If you want them to move at once, sort by
  `column` and `isDescending` every time the list is shown instead.
- A row must be the same row after it has changed, or it loses the focus. Use `key` in React and `createStore` in SolidJS. In
  csjsx, put what changes in a `Signal`, like the class `Order` in the list of orders.
- The list of orders is written for phones first. The CSS makes each row a card, and `@container (min-width: …)` makes it a table
  when there is room for one. It is the same HTML, so it is a table for screen readers in both cases.
- A filter needs no component. It is an ordinary field and `filter` or `Where`.

### Good to know about the components

- Always render the element that opens, even when it is closed. The browser hides it. You can render what is in it whenever you
  want.
- Don't give `<dialog>` a `display` of its own, since it would then show when it is closed too. Write `dialog[open]` if you must.
- Don't give the parts an `id` of your own, since they find each other by their ids.
- In React, an `onClick` of your own replaces the component's on the same element. It is fine on `item()`, `option()` and `tab()`,
  which have no events of their own.
- Values are text. Use the id, and look up the rest.
- Submenus, choosing several values and arrow keys between the cells of a table don't exist yet.
- Checkboxes, radio buttons, sliders and accordions are already in HTML, such as `<input type="checkbox" role="switch">` and
  `<details name="…">`. You can give them a look of your own with CSS, and they work in forms.

## Title, description, icon and language

You write what search engines and shared links show in the page. In csjsx the title has an element of its own, and the rest is
ordinary HTML in `<Head>`:

```csharp
<Title>{model.Name}</Title>
<Head>
    <meta name="description" content={model.Summary} />
    <meta property="og:image" content={model.ImageUrl} />
    <link rel="icon" href="/icon.svg" type="image/svg+xml" />
</Head>
```

- `<Title>` changes when a signal does. Only the server writes what is in `<Head>`, so it can use all of C#, and what is only
  needed there isn't sent to the browser.
- Every component on the page can have a `<Head>` of its own, and all of it is included. If there are several `<Title>`, the last
  one counts.
- In React, you write `<title>`, `<meta>` and `<link>` right in the component. In SolidJS, you use `<Title>`, `<Meta>` and `<Link>`
  from `@solidjs/meta`.
- An icon for all pages needs no element. Put it in `wwwroot/favicon.ico` and call `app.UseStaticFiles()`.

The language of the page, `lang` on `<html>`, is what `UseRequestLocalization` has chosen for the visitor. An app without it says
the language with `AddPageside(options => options.Language = "sv")`. Screen readers and search engines use it. If part of the page
is in another language, set `lang` on that element.

## Calling the server from csjsx

Mark a class with `[Server]` and take it as a parameter of `Page`. The methods run on the server when the page calls them, and you
write no endpoint.

```csharp
// Pages/Orders/OrderActions.cs
[Server]
public class OrderActions(OrderStore store)
{
    public Task SetTotal(int id, [Range(0.0, 1_000_000.0, ErrorMessage = "Invalid total.")] decimal total) => …
}

// Pages/Orders/Index.csjsx
public static View Page(OrdersIndex model, OrderActions actions)
{
    var error = Signal("");
    async Task Save(int id, decimal total)
    {
        try { await actions.SetTotal(id, total); }
        catch (HttpRequestException e) { error.Value = e.Message; }
    }
    …
}

// Program.cs
app.MapServerCalls();
```

**Protect the methods.** Anyone who can reach the app can call them with any values, and what protects the page doesn't protect
them. Put `[Authorize]` on the class or the method, and check that the user may change the very order that `id` points to. Pageside
stops calls from other websites, and methods that no page calls can't be reached.

- Attributes such as `[Range]` and `[Required]` are checked before the method runs, inside objects and lists too. Throw a
  `ValidationException` for what you check yourself.
- An error becomes an `HttpRequestException` in the page. When a value isn't valid, `StatusCode` is 400 and `Message` is the text
  from the attribute. Otherwise `Message` only says which status code it was.
- Each call gets a new object. The constructor gets the app's services, and `ClaimsPrincipal` or `HttpContext` if it wants them.
- The method must return a `Task`. Only what the page reads in the answer is sent to the browser. An object that the page sends
  back to the server must be whole, so then all its properties are sent.
- Other attributes, such as `[EnableRateLimiting]`, work as on an endpoint. `app.MapServerCalls().RequireAuthorization()` applies
  to all methods.

### Forms

A form is sent to a method on the server, and what the server says is wrong is shown at the right field.

```csharp
public record NewOrder(
    [Required(ErrorMessage = "Choose a customer.")] string Customer,
    [Required(ErrorMessage = "Enter a total.")] decimal? Total);

// In the class OrderActions
public Task Add(NewOrder order) => …

// Pages/Orders/New.csjsx
var form = Form(new NewOrder("", null), "It could not be saved. Try again.");
var total = form.Field(order => order.Total);
…
<form {...form.Element(actions.Add)}>
    <label {...total.Label}>Total</label>
    <input {...total.Input} step="0.01" />
    <p {...total.Error}>{total.Message}</p>
    …
    <p {...form.Error}>{form.Message}</p>
    <button>{form.IsSending ? "Saving…" : "Save"}</button>
</form>
```

`Form` is given what the fields start with, and what the user reads when the server doesn't answer or something else goes wrong.
The whole example is on `/orders/new` in `samples/Orders.CSharp`.

- The first field with an error gets the focus, and the error is connected to the field for screen readers. It goes away when the
  field is changed. Errors that belong to no field on the page end up in `form.Message`.
- The type of the field comes from the property. A `decimal` becomes a field for numbers, a `DateOnly` a date and a `bool` a
  checkbox. `Input` also fits on `<select>` and `<textarea>`. Attributes that you write on the element yourself take precedence.
- Use a type that can be null, such as `decimal?`, for a field that starts empty. A `decimal` must always be filled in, and the
  browser says so in its own way.
- The browser checks rules in the HTML, such as `required` and `maxlength`, before anything is sent. The server always checks the
  rules in C#.
- If the method finds an error itself, it throws a `ValidationException` with the name of the property:
  `new ValidationException(new ValidationResult("There is no such customer.", [nameof(order.Customer)]), null, null)`.
- Give `Element` a method of your own if something should happen afterwards. `form.Reset()` fills in what the form started with.
  With `form.Value` and `total.Value` you read and change what is in the fields.
- Catch `HttpRequestException` in that method when you want to say something in particular, such as that the user has been signed
  out.
- You can just as well send to an API with `HttpClient`. Call `EnsureSuccessStatusCode`, and the errors from
  `Results.ValidationProblem` are shown at the fields.
- The form needs JavaScript. What is sent before the page is ready is kept, and sent when it is.
- Radio buttons, files and fields for the rows of a list have no support of their own yet.

### HttpClient

For APIs that you already have, take an `HttpClient` as a parameter:

```csharp
public static View Page(OrdersIndex model, HttpClient http)
…
var rates = await http.GetFromJsonAsync<List<Rate>>("/api/rates");
using var answer = await http.PostAsJsonAsync("/api/orders", order);
```

- There are `GetFromJsonAsync`, `GetStringAsync`, `GetAsync`, `PostAsJsonAsync`, `PutAsJsonAsync`, `PatchAsJsonAsync`,
  `DeleteAsync` and `ReadFromJsonAsync`, with the address as text. There are no headers of your own and no files yet.
- The browser makes the call. The user is signed in when it goes to your own app, and other servers must allow the page with CORS.
- JSON is read and written as with `JsonSerializerOptions.Web`, and `decimal` and `long` are exact. `[JsonPropertyName]`,
  `[JsonIgnore]` and `JsonStringEnumConverter` on an enum are followed, but no other converters.
- A `DateTime` in a page doesn't know whether it is in UTC. Use `DateTimeOffset` when it matters.

### Waiting for an answer

```csharp
Effect(async cancellation =>
{
    var text = filter.Value;
    await Task.Delay(300, cancellation);
    found.Value = await actions.Search(text, cancellation);
});
```

- When `filter` changes, what is going on is canceled, on the server too. So here the page waits until the user stops typing, and
  an old answer never replaces a newer one.
- An `Effect` runs again when something changes that it read before its first `await`. Call `OnCleanup` before that too.
- A page can't wait while it is being rendered. Get what should show from the start in the endpoint.
- Show that something is going on with a `Signal<bool>`, as in `tests/Csjsx.App/Pages/Waiting.csjsx`.

## Deploying a new version

A page comes from the version of the app that showed it. When the servers are replaced one at a time, it can ask a server with
another version for its JavaScript and CSS, and then gets a 404. The page shows but has no styling, and nothing happens on a click.

So give the servers a folder that they share:

```csharp
builder.Services.AddPageside(options => options.SharedPath = "/mnt/pageside");
```

When a server starts, it puts the files of its version there, and it finds the files from all other versions. This goes for React,
SolidJS and csjsx.

- All servers must be able to write in the folder, and it must still be there when a server is replaced. It can be a volume or a
  network drive. If the app can't write in it, it doesn't start.
- Use a folder of its own. Everything in it can be fetched from the web, and whoever can change it decides what runs in your
  visitors' browsers.
- Pageside never removes anything from the folder. One version of `samples/Orders.React` takes 270 kB.
- The version that is running when you add the setting doesn't know about the folder. It works in both directions from the next
  time.

A csjsx page that is already open calls the new version of its methods on the server:

- Give new parameters a default value, as in `Add(NewOrder order, bool isUrgent = false)`. This goes for records too. Otherwise old
  pages get a 400.
- If the method is gone, or the page no longer uses it, old pages get a 404. The method hasn't run then, so you can ask the user to
  reload the page when `StatusCode` is `NotFound`.
- Only what the new page reads in an answer is sent. If it stops reading a property, old pages get no value there.

## Errors in the browser

Errors in the JavaScript of the pages happen at the users, so the server knows nothing about them. With one line in `Program.cs`
they end up in the app's log:

```csharp
app.MapBrowserErrors();
```

```
fail: Pageside.BrowserErrors[0]
      InvalidOperationException: There is no such order.
         at Save (https://example.com/pageside/Orders.Index-da03779ccd.js:46:17)
         on /orders in Mozilla/5.0 …
```

The pages then get a small script that sends what no code has caught, in React, SolidJS and csjsx. JavaScript and CSS that can't be
loaded are included too. Without the line, the pages get no script and the server accepts nothing.

- The error message, the place in the code, the address of the page without what comes after `?`, and the name of the browser are
  sent to your own app and nowhere else. An error message can contain information about the user.
- Errors from browser extensions and the scripts of others don't count.
- Anyone who can reach the app can send made-up errors. So a server writes at most 100 a minute, and a page sends at most 10.
- Call `reportError(error)` for an error that you have caught but still want in the log, such as in an error boundary in React.
- `Pageside.BrowserErrors` is the category in the log. Use it to filter.

## Tests

```sh
dotnet run --project src/Pageside.Build -- types src/packages tsconfig.types.json tsconfig.libraries.json tsconfig.json
dotnet test
```

The first command checks the types in `src/packages`. The browser tests download Chromium the first time. Set `CHROMIUM_PATH` if you
want to use a Chromium that is already installed, or `BROWSER` to `firefox` or `webkit` to run them in another browser. WebKit is
what Safari is built on.

GitHub runs the same on every PR and on `main`, see `.github/workflows/tests.yml`. There, the browser tests run in all three, and
with finished packages instead of the code in `src` on both Linux and Windows. It also checks that `models.ts` and `headless.d.ts`
are checked in as they should be.

It takes a Mac for the focus and Tab to work as in Safari, and GitHub often has none free. So the tests only run on one when you
start them yourself, with *Run workflow* under *Actions* > *Tests*.

## Publishing the packages

All packages have the same version. Start *Actions* > *Publish* > *Run workflow* on `main` and enter it. The workflow builds the
packages, runs the browser tests with them, publishes on NuGet, and creates a release on GitHub.

Try the same on your own computer, without publishing anything:

```sh
dotnet pack --output artifacts -p:Version=0.1.0
dotnet run scripts/test-packages.cs
```

The packages end up in the folder `artifacts`.

NuGet trusts the workflow, so there are no keys to keep. This is set up once: add a policy under *Trusted Publishing*, with the
organization as the owner of the packages, the repository `pageside/pageside`, the file `publish.yml` and the environment `release`.

## How it works

- `src/Pageside` has `AddPageside`, `UsePageside`, `MapPage` and `MapServerCalls`. It depends on nothing outside .NET.
- `src/Pageside.JavaScript` renders React and SolidJS on the server in a pool of V8 instances. Add it with `AddPagesideJavaScript()`. csjsx doesn't
  need it.
- `src/Pageside.Build` installs npm packages and builds the pages. `Pageside.JavaScript` uses it during development, and `dotnet publish`
  runs it.
- `src/packages` has the JavaScript that is Pageside's own in React and SolidJS. `Pageside.Build` has a copy, and puts it in the app
  as `node_modules/@pageside/client` and `node_modules/@pageside/headless`.
- `src/Pageside.Tool` is the command `dotnet pageside`. It has the part of `Pageside.Build` that installs packages.
- `src/Pageside.CSharp` and `src/Pageside.CSharp.Generator` together are csjsx. The code for the browser is in the folder `client`.
- `src/csjsx` is the extension to VS Code. The answers in `.csjsx` files come from `src/Pageside.CSharp.Editor`.
- `src/packages/headless` has the components for React and SolidJS, and `src/Pageside.CSharp.Headless` is the same for csjsx.

### React and SolidJS

The pages are built twice: split into files for the browser, and as a single file for the server. What the page needs is known from
`package.json`: with `solid-js` under `dependencies` the pages are in SolidJS, and with `react-dom` in React.

1. `Npm/PackageInstaller.cs` puts the packages in `node_modules`. It chooses versions by the same rules as npm. `Npm/Audit.cs` looks
   for known vulnerabilities in them.
2. `Esbuild.cs` starts esbuild and talks to it, in the same way as the npm package of esbuild does. JSX for SolidJS and what React
   and SolidJS need to keep the state are translated by Babel, which `Compiler.cs` runs in V8.
3. `TypeCheck.cs` runs TypeScript.

In the Development environment the app does this when it starts, and keeps the build in memory. `ClientBuilds.cs` looks for changes in
the files, and tells the pages that are open. `dotnet publish` does the same with `Pageside.Build.targets`, and puts the result in the
folder `pageside` of the published app. Nothing is fetched or built in production.

The versions of esbuild, TypeScript and Babel are in `src/Pageside.Build/tools/package.json`. The lock file beside it must have the
packages for all kinds of computers, and has them when Pageside makes it: remove it and run
`dotnet run --project src/Pageside.Build -- types src/Pageside.Build/tools`.

In Development, `Pages/models.ts` is written too, when the app starts and when `dotnet watch` changes it. The types follow the app's own JSON
settings, so an enum becomes, for example, `'new' | 'shipped'`. Check the file in, so that it is possible to build without starting
the app first. What only a `JsonConverter` of your own knows becomes `unknown`.

### csjsx

csjsx fetches nothing from npm, and adds no NuGet packages from others to the app. Everything happens in `dotnet build`, in a
generator:

1. `JsxLowering.cs` turns the JSX in the `.csjsx` files into ordinary C#. The server runs it as it is.
2. `Translator.cs` translates the page's `Page` method, and what it uses in the project, to JavaScript. It goes by what the C#
   compiler has understood of the code, so types and overloads are right.
3. The JavaScript and the CSS become strings in the app, which `UsePageside` sends to the browser.

In the browser there are four small libraries, from the folder `client`: `csjsx.js` updates the page, `dotnet.js` does what .NET
does with, for example, `decimal`, dates and LINQ, `http.js` calls the server and `form.js` takes care of forms. A page only gets the
ones it needs. `csjsx.js` takes over the HTML that `Server.cs` writes, so the two must be changed together. So must `form.js` and
`Forms.cs`.

A page is a class with the same name as the file and a method called `Page`. The view model needs no attributes besides `[Page]`.
Only the properties that the page reads are sent to the browser.

This works in a page:

- `int`, `long`, `double`, `decimal`, dates, enums, text, tuples, lists, `Dictionary` and `HashSet`
- most of LINQ, strings and `Math`, pattern matching, lambdas and local functions
- classes and records of your own that don't inherit from another
- `ToString` and interpolation with formats such as `N2`, `C`, `P1` and `d MMMM yyyy`
- `async` and `await` in events and in `Effect`, with `Task.Delay`, `Task.WhenAll` and `CancellationToken`
- [classes of your own on the server, forms and `HttpClient`](#calling-the-server-from-csjsx)
- `try` with different `catch` for different exceptions, with `when` too

Text is the same in the browser as on the server, with the server's `CurrentCulture`. Choose the language with
`UseRequestLocalization`.

Anything else stops the build with an error on the line where it is, such as `DateTime.Now`, `Regex` and inheritance. If you need
something that only exists in JavaScript, mark a static method with `[JavaScript("navigator.language")]`. The server then runs the
C# of the method, which should give the same answer. The method can return a `Task`, and then the page waits for it.

A library can have a JavaScript file of its own, which `[JavaScript]` can then use. Mark the library with
`[assembly: JavaScriptModule("name")]` and embed the file as `name.js`.

Clicks that are made and forms that are sent before the page is ready are kept by a small script in the page's `<head>`, and run
afterwards. If a Content Security Policy stops scripts in the page they are lost, but the page works.

Components from npm don't work in csjsx. Use React or SolidJS for pages that need them.

The colors in the editor are in `src/csjsx/csjsx.tmLanguage.json`. They add markup to the color rules for C# that the editor already
has. `JsxLowering.cs` also decides what is markup, so change the two together. A test compares them.

Suggestions, errors and names in the editor come from Roslyn. The C# extension has already started a server with the project in it,
and the extension in `src/csjsx` asks it to load `Pageside.CSharp.Editor`. There, the `.csjsx` files are turned into C# with the same
`JsxLowering.cs` as in the build. It keeps track of where each character comes from, so that a question about a place in the file
becomes a question about the same place in the C# code. The elements in HTML come from VS Code's own support for HTML.

For `.cs` files the server answers as usual, but it only sees the C# code that the `.csjsx` files become. The extension replaces
those places with the ones in the `.csjsx` files, and takes over a rename when the name is there.

The way into the server is open to other extensions but marked as experimental, so Microsoft may change it. A test starts the same
server and asks it in the same way. NuGet downloads it, about 65 MB, the first time you build the tests.

Write classes that only apply sometimes as `class:active={condition}`.

### Headless

Everything that the components do is in a single file, `src/packages/headless/headless.js`. React and SolidJS each have a thin layer on
top of it, and csjsx sends the same file to the browser. The C# only has the attributes that the server writes. A test compares the
HTML from all three, so change `headless.js` and `Components.cs` together. `headless.d.ts` is made by
the first command under [Tests](#tests).

As much as possible is left to the browser. What opens is a `popover` or a `<dialog>`, so it is on top, closes with Escape and gives
back the focus without any portals or focus traps in the library. For browsers without `position-area`, the position is calculated in
JavaScript.

## Good to know

- It is SolidJS 1.9. Version 2 is still a preview.
- `RenderTimeout` stops a page that gets stuck in V8, but not a csjsx page.
- V8 isn't Node. `fetch`, timers, `URL` and the file system are missing when a page is rendered on the server. Get the data in C#.
- Variables outside the components live on between requests and are shared by all visitors. Never put user data there.
- In React and SolidJS the whole view model is sent to the browser, even fields that the page doesn't show.
- In React and SolidJS `decimal` and `long` become `number`, which can lose precision.
