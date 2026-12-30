using Microsoft.Playwright;

namespace Browser.Tests;

/// <summary>A page that is open in a browser. Closing it fails the test if there were any errors or warnings.</summary>
internal sealed class Visit : IAsyncDisposable
{
    private readonly IBrowserContext _context;
    private readonly List<string> _problems = [];

    private Visit(IBrowserContext context, IPage page)
    {
        (_context, Page) = (context, page);
        page.PageError += (_, error) => _problems.Add(error);
        page.Console += (_, message) =>
        {
            if (message.Type is "error" or "warning" && !message.Location.EndsWith("/favicon.ico:0:0"))
            {
                _problems.Add(message.Text);
            }
        };
    }

    /// <summary>Tells a visit from the others.</summary>
    public const string Header = "X-Visit";

    public IPage Page { get; }

    /// <param name="scripts">Decides when the scripts come. Without it, the page is ready to use.</param>
    public static async Task<Visit> Open(
        BrowserFixture fixture, string app, string path, Func<IRoute, Task>? scripts = null, int width = 1280)
    {
        var context = await fixture.Browser.NewContextAsync(
            new()
            {
                BaseURL = fixture.Apps[app],
                ViewportSize = new() { Width = width, Height = 720 },
                ExtraHTTPHeaders = new Dictionary<string, string> { [Header] = Guid.NewGuid().ToString() },
            });
        context.SetDefaultTimeout(BrowserFixture.Timeout);
        var visit = new Visit(context, await context.NewPageAsync());
        if (scripts is not null)
        {
            await visit.Page.RouteAsync("**/*.js", scripts);
            await visit.Page.GotoAsync(path, new() { WaitUntil = WaitUntilState.Commit });
            return visit;
        }

        await visit.Page.GotoAsync(path);
        // React takes over the page in steps.
        await visit.Page.WaitForFunctionAsync(
            "isReact => !isReact || Object.keys(document.querySelector('main')).some(k => k.startsWith('__reactProps'))", app == "React");
        return visit;
    }

    public ILocator Button(string name) => Page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    public ILocator Item(string name) => Page.GetByRole(AriaRole.Menuitem, new() { Name = name });

    public ILocator Option(string name) => Page.GetByRole(AriaRole.Option, new() { Name = name });

    public async Task Press(params string[] keys)
    {
        // Tab only goes to fields in Safari, unless the user has chosen something else. Option and Tab goes to everything.
        var hasOwnTab = OperatingSystem.IsMacOS() && Page.Context.Browser!.BrowserType.Name == BrowserType.Webkit;
        foreach (var key in keys)
        {
            await Page.Keyboard.PressAsync(hasOwnTab && key.EndsWith("Tab") ? $"Alt+{key}" : key);
            // The browser tells the page a moment later that it has closed something. Nobody presses keys that fast.
            await Page.EvaluateAsync("() => new Promise(done => setTimeout(done))");
        }
    }

    /// <summary>Presses keys that belong together. The page's clock stands still, so that they do on a slow computer too.</summary>
    public async Task PressAtOnce(params string[] keys)
    {
        await Page.Clock.InstallAsync();
        await Page.Clock.PauseAtAsync(DateTime.UtcNow.AddMinutes(1));
        foreach (var key in keys)
        {
            await Page.Keyboard.PressAsync(key);
        }

        await Page.Clock.ResumeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeAsync();
        Assert.Empty(_problems);
    }
}
