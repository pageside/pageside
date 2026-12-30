using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Browser.Tests;

/// <summary>Tests pages in csjsx that call the server, with their own classes and with HttpClient.</summary>
public sealed class CallTests(BrowserFixture fixture)
{
    [Fact]
    public async Task A_page_calls_the_server()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/calls");

        await Click("Get", "Coffee & <tea> 12.50 2026-12-01 Bottom 9007199254740993 new");
        await Click("Get nothing", "None");
        await Click("Get text", "Å\"\\ on /pageside/Calls/Shop.Get-2");
        await Click("Rename", "Done");
        await Click("Order", "25.30");
        await Click("Pack", "1|2|1.5|Bottom|Bottom||0001-01-01|y|null");
        await Click("Read", "Reports 1");
        await Click("Send", "Done");
        await Click("Load", "Coffee & <tea> 12.50 2026-12-01 Bottom 9007199254740993 new; Åäö 0.10 2025-01-02 Top 2 ");
        await Click("Post", "Created 7 4");

        async Task Click(string button, string text)
        {
            await visit.Button(button).ClickAsync();
            await Expect(visit.Page.Locator("#text")).ToHaveTextAsync(text);
            await Expect(visit.Page.Locator("#error")).ToHaveTextAsync("");
        }
    }

    [Fact]
    public async Task A_page_gets_to_know_what_went_wrong()
    {
        await using var context = await Context("Cases");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/calls");

        await Click("Rename to nothing", "BadRequest: It needs a name.");
        await Click("Rename to taken", "BadRequest: The name is taken.");
        await Click("Order too few", "BadRequest: Between 1 and 9.");
        await Click("Check", "BadRequest: From 1 to 5.");
        await Click("Crash", "InternalServerError: Response status code does not indicate success: 500 (Internal Server Error).");
        await Click("Load nothing", "NotFound: Response status code does not indicate success: 404 (Not Found).");
        await Click("Who am I", "Log in");
        await Click("Read own", "Log in");
        await page.APIRequest.GetAsync("/log-in");
        foreach (var (button, text) in new[] { ("Who am I", "Åsa"), ("Read own", "OwnReports 1"), ("Read own by name", "x for Åsa") })
        {
            await page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync();
            await Expect(page.Locator("#text")).ToHaveTextAsync(text);
        }

        await context.SetOfflineAsync(true);
        foreach (var button in new[] { "Load", "Get" })
        {
            await page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync();
            // Each browser has its own words for it.
            await Expect(page.Locator("#error")).ToHaveTextAsync(new Regex("^No answer: ."));
        }

        async Task Click(string button, string error)
        {
            await page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync();
            await Expect(page.Locator("#error")).ToHaveTextAsync(error);
            await Expect(page.Locator("#text")).ToHaveTextAsync("");
        }
    }

    [Fact]
    public async Task What_nobody_waits_for_is_canceled()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/calls");
        var search = visit.Page.GetByLabel("Search");
        var isCanceled = new TaskCompletionSource();
        var asked = new List<string>();
        visit.Page.Request += (_, request) => asked.Add(request.PostData!);
        visit.Page.RequestFailed += (_, _) => isCanceled.SetResult();

        await search.FillAsync("slow");
        // What is canceled before the server has begun never gets to the method.
        Assert.True(SpinWait.SpinUntil(() => fixture.Stock.Slow == 1, TimeSpan.FromSeconds(4)));
        await search.FillAsync("å");

        await isCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await Expect(visit.Page.Locator("#found")).ToHaveTextAsync("å: 1");
        Assert.Equal(["""{"text":"slow"}""", """{"text":"å"}"""], asked);
        // The server is told a moment later.
        Assert.True(SpinWait.SpinUntil(() => fixture.Stock.Canceled == 1, TimeSpan.FromSeconds(4)));
    }

    [Fact]
    public async Task What_is_changed_in_the_table_is_saved()
    {
        await using var visit = await Visit.Open(fixture, "Csjsx", "/orders");
        await visit.Button("430,00 kr").ClickAsync();
        await visit.Page.GetByLabel("Summa").FillAsync("99.95");
        await Saved("SetTotal");
        await visit.Button("Ring före leverans").ClickAsync();
        await visit.Page.GetByLabel("Notering").FillAsync("Åk \"runt\" </script>");
        await Saved("SetNote");

        await visit.Page.ReloadAsync();

        await Expect(visit.Button("99,95 kr")).ToBeVisibleAsync();
        await Expect(visit.Button("Åk \"runt\" </script>")).ToBeVisibleAsync();

        Task Saved(string method) => visit.Page.RunAndWaitForResponseAsync(
            () => visit.Press("Enter"), response => response.Url.EndsWith(method) && response.Status == 204);
    }

    [Fact]
    public async Task What_the_server_does_not_save_is_changed_back()
    {
        await using var context = await Context("Csjsx");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/orders");
        await Change("430,00 kr", "Summa", "2000000");
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Summan måste vara mellan 0 och 1 000 000 kr.");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "430,00 kr" })).ToBeVisibleAsync();

        await context.SetOfflineAsync(true);
        await Change("Ring före leverans", "Notering", "Ring inte");
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Det gick inte att spara. Försök igen.");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Ring före leverans" })).ToBeVisibleAsync();

        await context.SetOfflineAsync(false);
        await Change("Ring före leverans", "Notering", "Ring inte");
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Ring inte" })).ToBeVisibleAsync();

        async Task Change(string button, string label, string value)
        {
            await page.GetByRole(AriaRole.Button, new() { Name = button }).ClickAsync();
            await page.GetByLabel(label).FillAsync(value);
            await page.Keyboard.PressAsync("Enter");
        }
    }

    /// <summary>For pages where the browser tells about requests that fail, as it should.</summary>
    private async Task<IBrowserContext> Context(string app)
    {
        var context = await fixture.Browser.NewContextAsync(new()
        {
            BaseURL = fixture.Apps[app],
            ExtraHTTPHeaders = new Dictionary<string, string> { [Visit.Header] = Guid.NewGuid().ToString() },
        });
        context.SetDefaultTimeout(BrowserFixture.Timeout);
        return context;
    }
}
