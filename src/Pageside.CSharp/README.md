# Pageside.CSharp

Pages in C# with JSX for ASP.NET Core, without Node and npm.

> Things can still change from one version to the next, until version 1.0.

```sh
dotnet add package Pageside.CSharp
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

Go on with [Your first page](https://github.com/pageside/pageside/blob/main/docs/first-page.md#c-with-jsx) and [Pages in C#](https://github.com/pageside/pageside/blob/main/docs/csharp.md). Menus,
dialogs and other components are in [Pageside.Headless](https://www.nuget.org/packages/Pageside.Headless).

## License

[MIT](https://github.com/pageside/pageside/blob/main/LICENSE). Provided "as is", without warranty of any kind. You use it at your own risk.
