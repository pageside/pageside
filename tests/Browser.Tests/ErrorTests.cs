using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Browser.Tests;

/// <summary>Tests that errors in the browser are sent to the server, which writes them in its log.</summary>
public sealed class ErrorTests(BrowserFixture fixture)
{
    [Theory]
    [InlineData("React")]
    [InlineData("Preact")]
    [InlineData("Csjsx")]
    public async Task The_server_gets_what_nobody_has_caught(string app)
    {
        await using var visit = await Errors.Open(fixture, app, page => page.RouteAsync("**/own.js", route => route.FulfillAsync(new()
        {
            ContentType = "text/javascript",
            Body = """
                function save() { throw new TypeError('First') }
                setTimeout(save)
                setTimeout(save)
                Promise.reject(new Error('Second'))
                Promise.reject('Third')
                """,
        })));
        Assert.Empty(visit.Messages);

        await visit.Page.EvaluateAsync("""
            () => setTimeout(() => {
              const error = new Error('An extension')
              error.stack = 'Error: An extension\n    at chrome-extension://abc/content.js:1:2'
              throw error
            })
            """);
        await visit.Page.AddScriptTagAsync(new() { Url = "/own.js" });

        // The same error is sent once.
        await visit.Expect("Error: Second", "Third", "TypeError: First");
        var first = visit.Sent.Single(e => e.GetProperty("message").GetString() == "TypeError: First");
        Assert.Matches(@"^(at save \(|save@)http://\S+/own\.js:1:\d+", first.GetProperty("stack").GetString());
        Assert.Equal("/orders", first.GetProperty("path").GetString());
    }

    [Theory]
    [InlineData("React")]
    [InlineData("Preact")]
    [InlineData("Csjsx")]
    public async Task The_server_gets_to_know_about_files_that_do_not_load(string app)
    {
        await using var visit = await Errors.Open(fixture, app, page =>
            page.RouteAsync(new Regex(@"Index-[^/]*\.(js|css)$"), route => route.FulfillAsync(new() { Status = 404 })));

        await visit.Expect(
            new Regex(@"^Couldn't load http://\S+Index-\S+\.css$"),
            // React imports it, and each browser has its own words for that. Safari doesn't say what it was.
            new Regex(@"^((Couldn't load|TypeError: .+:) http://\S+Index-\S+\.js|TypeError: Importing a module script failed\.)$"));
    }

    // Preact says nothing about it in a published app.
    [Theory]
    [InlineData("React")]
    [InlineData("Csjsx")]
    public async Task The_server_gets_to_know_when_the_HTML_is_not_what_the_page_expects(string app)
    {
        await using var visit = await Errors.Open(fixture, app, page => page.RouteAsync("**/orders", async route =>
        {
            var answer = await route.FetchAsync();
            await route.FulfillAsync(new() { Response = answer, Body = (await answer.TextAsync()).Replace("<h1", "<div>x</div><h1") });
        }));

        await visit.Expect(new Regex("Error: "));
    }

    /// <summary>A page with errors, and what it has told the server about them.</summary>
    private sealed class Errors(IBrowserContext context, IPage page) : IAsyncDisposable
    {
        public IPage Page => page;

        public List<JsonElement> Sent { get; } = [];

        public IEnumerable<string> Messages => Sent.Select(e => e.GetProperty("message").GetString()!);

        public static async Task<Errors> Open(BrowserFixture fixture, string app, Func<IPage, Task> prepare)
        {
            var context = await fixture.Browser.NewContextAsync(new() { BaseURL = fixture.Apps[app] });
            var visit = new Errors(context, await context.NewPageAsync());
            visit.Page.Response += (_, response) =>
            {
                if (response.Request.Method == "POST" && response.Url.EndsWith("/pageside/errors") && response.Status == 204)
                {
                    lock (visit.Sent)
                    {
                        visit.Sent.Add(JsonDocument.Parse(response.Request.PostData!).RootElement);
                    }
                }
            };
            await prepare(visit.Page);
            await visit.Page.GotoAsync("/orders");
            return visit;
        }

        public Task Expect(params string[] messages) => Expect([.. messages.Select(m => new Regex($"^{Regex.Escape(m)}$"))]);

        public async Task Expect(params Regex[] messages)
        {
            for (var i = 0; i < 50 && Count() < messages.Length; i++)
            {
                await Task.Delay(100, TestContext.Current.CancellationToken);
            }

            // Then there is time for one too many.
            await Task.Delay(100, TestContext.Current.CancellationToken);
            Assert.Equal(messages.Length, Count());
            Assert.All(messages, expected => Assert.Single(Messages, m => expected.IsMatch(m)));
        }

        private int Count()
        {
            lock (Sent)
            {
                return Sent.Count;
            }
        }

        public ValueTask DisposeAsync() => context.DisposeAsync();
    }
}
