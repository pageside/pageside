# In production

`dotnet publish` makes everything that the app needs. In React it builds the pages too, and nothing is fetched or built when the
app runs. The server needs neither Node nor access to npm.

There are three things to think about when others use the app: what happens when you replace it with a new version, how you get to
know about errors in the browser, and which scripts the browser may run. If the first visitor has to wait, you can also make the app
start faster.

## New versions

A page comes from the version of the app that showed it. When the servers are replaced one at a time, it can ask a server with
another version for its JavaScript and CSS, and then gets a 404. The page shows but has no styling, and nothing happens on a click.

So give the servers a folder that they share:

```csharp
builder.Services.AddPageside(options => options.SharedPath = "/mnt/pageside");
```

When a server starts, it puts the files of its version there, and it finds the files from all other versions. This goes for both
React and C#.

- All servers must be able to write in the folder, and it must still be there when a server is replaced. It can be a volume or a
  network drive. If the app can't write in it, it doesn't start.
- Use a folder of its own. Everything in it can be fetched from the web, and whoever can change it decides what runs in your
  visitors' browsers.
- Pageside never removes anything from the folder. One version of `samples/Orders.React` takes about 450 kB.
- The version that is running when you add the setting doesn't know about the folder. It works in both directions from the next
  time.

A page in C# that is already open calls the new version of its methods on the server:

- Give new parameters a default value, as in `Add(NewOrder order, bool isUrgent = false)`. This goes for records too. Otherwise old
  pages get a 400.
- If the method is gone, or the page no longer uses it, old pages get a 404. The method hasn't run then, so you can ask the user to
  reload the page when `StatusCode` is `NotFound`.
- Only what the new page reads in an answer is sent. If it stops reading a property, old pages get no value there.

## A faster start

Your pages in React become .NET code when you publish, and .NET makes machine code of it when it runs the first time. The first visitor
after a start waits for that. With many components it can be a second or two. One line in the project file has it done when you
publish instead, for your own code, Pageside and the pages:

```xml
<PublishReadyToRun>true</PublishReadyToRun>
```

From the start of the app until the first page has come, on a computer with 4 processors:

| Page | Without | With |
| --- | --- | --- |
| `/orders` in `samples/Orders.React` | 0.5 s | 0.4 s |
| A page with MUI | 1.1 s | 0.5 s |
| A page with Ant Design | 2.3 s | 1.1 s |

- The app is then for one kind of computer. Say which one if it isn't the same as the one that publishes, such as
  `dotnet publish --runtime linux-x64`.
- The published app gets larger. The .NET code of the pages takes about three times as much space: 21 MB in place of 7 MB for an app
  with both MUI and Ant Design.
- In the first seconds after the first page, the next ones are a little slower than without it. After that they are as fast.
- NuGet gets the program that makes the machine code from Microsoft the first time.

It is a setting in .NET, and Microsoft tells more about it in
[ReadyToRun](https://learn.microsoft.com/dotnet/core/deploying/ready-to-run). An app with all its pages in C# starts about as fast
without it.

## Compressed files

A published app sends its JavaScript and CSS compressed, with Brotli or gzip depending on what the browser knows. That goes for
React, Preact and C#, and there is nothing to set up. During development nothing is compressed.

HTML is not compressed. ASP.NET Core can do that with
[`UseResponseCompression`](https://learn.microsoft.com/aspnet/core/performance/response-compression), which leaves Pageside's own files as
they are. Read there first about the risks over HTTPS, since a page can have things in it that only one user may see.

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

Pages with JavaScript then get a small script that sends what no code has caught, in React and C#. JavaScript and CSS that
can't be loaded are included too. A page without JavaScript doesn't get the script, and without the line in `Program.cs` no page does.

- The error message, the place in the code, the address of the page without what comes after `?`, and the name of the browser are
  sent to your own app and nowhere else. An error message can contain information about the user.
- Errors from browser extensions and the scripts of others don't count.
- Anyone who can reach the app can send made-up errors. So a server writes at most 100 a minute, and a page sends at most 10.
- Call `reportError(error)` for an error that you have caught but still want in the log, such as in an error boundary in React.
- `Pageside.BrowserErrors` is the category in the log. Use it to filter.

## Content-Security-Policy

A [Content-Security-Policy](https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/CSP) tells the browser which scripts it may run. If
somebody manages to get a script of their own into a page, nothing happens. You decide what the policy says, and
`GetCspNonce()` gives a new nonce for each request:

```csharp
app.Use((context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy =
        $"default-src 'self'; script-src 'nonce-{context.GetCspNonce()}' 'strict-dynamic'; object-src 'none'; base-uri 'none'";
    return next(context);
});
app.UsePageside();
```

Put it before `UsePageside()`, and after `UseExceptionHandler()` if you have that, so that the error page has the policy too. When the app has
asked for the nonce, Pageside puts it on all scripts and all CSS that it adds, in React, Preact and C#, and also while you develop.

- A script or CSS of your own in a page needs the nonce too: `<script nonce={nonce}>`. Give it to the page in the view model. Pageside
  doesn't add it, since it can't know if it is you who wrote the script.
- What is in an attribute, such as `style={{ color }}` in React, can't have a nonce. With the policy above, styles in the HTML from the
  server are stopped. Use classes, or add `style-src 'self'; style-src-attr 'unsafe-inline'`.
- `dotnet watch` adds a script to the pages while you develop, and it has no nonce. If you use it, leave out the policy during development:
  `if (!app.Environment.IsDevelopment())`.
- Don't save the pages in a cache for several users, such as `UseOutputCache()`. Then they would all get the same nonce.
