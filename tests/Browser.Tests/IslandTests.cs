using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Browser.Tests;

/// <summary>Tests that the browser gets JavaScript for what is marked for it, and for nothing else.</summary>
public sealed class IslandTests(BrowserFixture fixture)
{
    // Runs before the page's own scripts, which wait for the whole document.
    private const string MarkElements = """
        document.addEventListener('readystatechange', () =>
          document.readyState === 'interactive' && document.body.querySelectorAll('*').forEach(e => { e.fromServer = true }))
        """;

    [Theory]
    [InlineData("React")]
    [InlineData("Preact")]
    [InlineData("Csjsx")]
    public async Task A_page_without_anything_for_the_browser_has_no_JavaScript(string app)
    {
        await using var context = await fixture.Browser.NewContextAsync(new() { BaseURL = fixture.Apps[app] });
        var page = await context.NewPageAsync();
        var files = new List<string>();
        page.Request += (_, request) => files.Add(new Uri(request.Url).AbsolutePath);

        var html = await (await page.GotoAsync("/orders/3"))!.TextAsync();

        await Assertions.Expect(page).ToHaveTitleAsync("Order 3");
        await Assertions.Expect(page.GetByRole(AriaRole.Definition)).ToHaveTextAsync(["Norrlands Trä", "15 december 2026", "Ny", "430,00 kr", "Ring före leverans"]);
        await Assertions.Expect(page.Locator("dl")).ToHaveCSSAsync("display", "grid");
        Assert.DoesNotContain("<script", html);
        // Nor anything that only JavaScript would need.
        Assert.DoesNotContain("<!--", html);
        Assert.Matches(@"^/orders/3 /pageside/[\w.-]+\.css$", string.Join(' ', files.Where(f => f != "/favicon.ico")));
    }

    [Theory]
    [InlineData("React")]
    [InlineData("Preact")]
    [InlineData("Csjsx")]
    public async Task The_browser_only_takes_over_what_is_marked(string app)
    {
        await using var context = await fixture.Browser.NewContextAsync(new() { BaseURL = fixture.Apps[app] });
        var page = await context.NewPageAsync();
        var problems = Problems(page);
        var scripts = new List<IResponse>();
        page.Response += (_, response) =>
        {
            if (response.Url.EndsWith(".js"))
            {
                scripts.Add(response);
            }
        };
        await page.AddInitScriptAsync(MarkElements);
        await page.GotoAsync("/");
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(4);

        await page.GetByLabel("Kund").FillAsync("nor");

        await Assertions.Expect(page.GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["Norrlands Trä"]);
        await page.GetByLabel("Kund").FillAsync("x");
        await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Ingen kund heter så.");
        Assert.True(await page.EvaluateAsync<bool>("[...document.body.querySelectorAll('*')].every(e => e.fromServer)"));
        var code = string.Concat(await Task.WhenAll(scripts.Select(s => s.TextAsync())));
        Assert.Contains("Ingen kund heter", code);
        Assert.DoesNotContain("att skickas", code);
        Assert.Empty(problems);
    }

    [Fact]
    public async Task Islands_in_CSharp_can_be_anywhere_on_a_page_and_be_given_all_kinds_of_data()
    {
        await using var context = await fixture.Browser.NewContextAsync(new() { BaseURL = fixture.Apps["Cases"] });
        var page = await context.NewPageAsync();
        var problems = Problems(page);
        await page.AddInitScriptAsync(MarkElements);
        await page.GotoAsync("/islands");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("2 items in utf-8");
        await Assertions.Expect(page.Locator("#values")).ToHaveTextAsync("12.50 2026-12-29 none 9007199254740994 <b> Bottom 01:30:00 </script> <!--/island-->");

        await page.GetByRole(AriaRole.Button, new() { Name = "Times 1" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Open 2" }).ClickAsync();
        await page.GetByLabel("Count Two").FillAsync("6");

        await Assertions.Expect(page.Locator("#values")).ToHaveTextAsync("25.00 2026-12-30 none 9007199254740995 <b> Bottom 01:30:00 </script> <!--/island-->");
        await Assertions.Expect(page.GetByRole(AriaRole.Row)).ToHaveTextAsync(["OneOpen 1", "TwoClose 2"]);
        await Assertions.Expect(page.Locator(".more")).ToHaveTextAsync("Many Two");
        // What the browser adds has an id of its own.
        Assert.Equal(5, await page.EvaluateAsync<int>("new Set([...document.querySelectorAll('[id^=g], [id^=i]')].map(e => e.id)).size"));
        Assert.Equal(1, await page.EvaluateAsync<int>("[...document.body.querySelectorAll('*')].filter(e => !e.fromServer).length"));

        await page.GetByRole(AriaRole.Button, new() { Name = "Call" }).ClickAsync();
        await Assertions.Expect(page.Locator("#answer")).ToHaveTextAsync("Coffee & <tea>");
        await page.GetByRole(AriaRole.Button, new() { Name = "Request" }).ClickAsync();
        await Assertions.Expect(page.Locator("#answer")).ToHaveTextAsync("Found one");
        Assert.Empty(problems);
    }

    [Fact]
    public async Task Islands_in_CSharp_get_what_was_done_before_they_were_ready()
    {
        await using var context = await fixture.Browser.NewContextAsync(new() { BaseURL = fixture.Apps["Cases"] });
        var page = await context.NewPageAsync();
        var isDone = new TaskCompletionSource();
        await page.RouteAsync("**/*.js", async route =>
        {
            await isDone.Task;
            await route.ContinueAsync();
        });
        await page.GotoAsync("/islands", new() { WaitUntil = WaitUntilState.Commit });
        await page.GetByRole(AriaRole.Button, new() { Name = "Open 1" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Own script" }).ClickAsync();
        await page.GetByLabel("Count One").FillAsync("7");
        isDone.SetResult();

        await Assertions.Expect(page.GetByRole(AriaRole.Row)).ToHaveTextAsync(["OneClose 1", "TwoOpen 2"]);
        await Assertions.Expect(page.Locator(".more")).ToHaveTextAsync("Many One");
        // Its script isn't a part of any island, so it has already done this.
        await Assertions.Expect(page).ToHaveTitleAsync("Islands!");
    }

    [Fact]
    public async Task A_form_beside_the_islands_does_not_wait_for_them()
    {
        await using var context = await fixture.Browser.NewContextAsync(new() { BaseURL = fixture.Apps["Cases"] });
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/*.js", _ => Task.CompletedTask);
        await page.GotoAsync("/islands", new() { WaitUntil = WaitUntilState.Commit });
        await page.GetByLabel("Text").FillAsync("it");

        await page.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();

        await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/search\?text=it$"));
        await Assertions.Expect(page.Locator("body")).ToHaveTextAsync("Found it");
    }

    private static List<string> Problems(IPage page)
    {
        var problems = new List<string>();
        page.PageError += (_, error) => problems.Add(error);
        page.Console += (_, message) =>
        {
            if (message.Type is "error" or "warning" && !message.Location.EndsWith("/favicon.ico:0:0"))
            {
                problems.Add(message.Text);
            }
        };
        return problems;
    }
}
