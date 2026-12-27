# Pageside.Csjsx

Pages in C# with JSX for ASP.NET Core. They are rendered on the server and run in the browser as JavaScript, without Node
and npm.

```sh
dotnet add package Pageside.Csjsx
```

```csharp
builder.Services.AddPageside();
// …
app.UsePageside();
app.MapPage("/", () => new CounterModel(1));

[Page("Counter")]
public record CounterModel(int Start);
```

```csharp
// Pages/Counter.csjsx
public static class Counter
{
    public static View Page(CounterModel model)
    {
        var count = Signal(model.Start);
        return <button onclick={() => count.Value++}>Clicked {count} times</button>;
    }
}
```

Menus, dialogs and other components are in `Pageside.Csjsx.Headless`. More is in the [README on GitHub](https://github.com/pageside/pageside#readme), which is in Swedish.
