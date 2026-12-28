# In production

`dotnet publish` makes everything that the app needs. In React and SolidJS it builds the pages too, and nothing is fetched or built
when the app runs. The server needs neither Node nor access to npm.

There are two things to think about when others use the app: what happens when you replace it with a new version, and how you get to
know about errors in the browser.

## New versions

A page comes from the version of the app that showed it. When the servers are replaced one at a time, it can ask a server with
another version for its JavaScript and CSS, and then gets a 404. The page shows but has no styling, and nothing happens on a click.

So give the servers a folder that they share:

```csharp
builder.Services.AddPageside(options => options.SharedPath = "/mnt/pageside");
```

When a server starts, it puts the files of its version there, and it finds the files from all other versions. This goes for React,
SolidJS and C#.

- All servers must be able to write in the folder, and it must still be there when a server is replaced. It can be a volume or a
  network drive. If the app can't write in it, it doesn't start.
- Use a folder of its own. Everything in it can be fetched from the web, and whoever can change it decides what runs in your
  visitors' browsers.
- Pageside never removes anything from the folder. One version of `samples/Orders.React` takes about 300 kB.
- The version that is running when you add the setting doesn't know about the folder. It works in both directions from the next
  time.

A page in C# that is already open calls the new version of its methods on the server:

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

Pages with JavaScript then get a small script that sends what no code has caught, in React, SolidJS and C#. JavaScript and CSS that
can't be loaded are included too. A page without JavaScript doesn't get the script, and without the line in `Program.cs` no page does.

- The error message, the place in the code, the address of the page without what comes after `?`, and the name of the browser are
  sent to your own app and nowhere else. An error message can contain information about the user.
- Errors from browser extensions and the scripts of others don't count.
- Anyone who can reach the app can send made-up errors. So a server writes at most 100 a minute, and a page sends at most 10.
- Call `reportError(error)` for an error that you have caught but still want in the log, such as in an error boundary in React.
- `Pageside.BrowserErrors` is the category in the log. Use it to filter.
