# Pageside.CSharp

Pages in C# with JSX for ASP.NET Core, without Node and npm.

> **Experimental.** All versions are previews, and things can change from one to the next.

```sh
dotnet add package Pageside.CSharp --prerelease
```

```csharp
// Program.cs
builder.Services.AddPageside();
// …
app.UsePageside();
app.MapPage("/", () => new CounterModel("Pageside", 1));

[Page("Counter")]
public record CounterModel(string Name, int Start);
```

```csharp
// Pages/Counter.csjsx
public static class Counter
{
    // Only on the server. The browser gets HTML.
    public static View Page(CounterModel model) =>
        <main>
            <h1>Hello from {model.Name}</h1>
            <Button start={model.Start} />
        </main>;

    // In the browser too, so this part gets JavaScript.
    [Client]
    static View Button(int start)
    {
        var count = Signal(start);
        return <button onclick={() => count.Value++}>Clicked {count} times</button>;
    }
}
```

Menus, dialogs, lists and other components without a look of their own are in the package too. They take care of the keyboard, the
focus and what a screen reader says, and you write the elements and the CSS:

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

Go on with [Your first page](https://github.com/pageside/pageside/blob/main/docs/first-page.md#c-with-jsx),
[Pages in C#](https://github.com/pageside/pageside/blob/main/docs/csharp.md) and
[Components](https://github.com/pageside/pageside/blob/main/docs/components.md).
