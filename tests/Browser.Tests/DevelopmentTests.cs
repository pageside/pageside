extern alias solid;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Playwright;

namespace Browser.Tests;

/// <summary>Changes the files of a page while the app is running, in a copy of the sample app.</summary>
public sealed class DevelopmentTests(BrowserFixture fixture) : IDisposable
{
    private readonly string _copy = Directory.CreateTempSubdirectory("pageside").FullName;

    [Fact]
    public Task A_saved_React_page_changes_in_the_browser_and_keeps_its_state() =>
        Run<Program>(async page =>
        {
            Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>Alla ordrar</h1>");

            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Alla ordrar");
            await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");
            await Assertions.Expect(page.GetByRole(AriaRole.Row)).ToHaveCountAsync(2);

            // The second time, the page isn't the one that the app sent.
            Save("Pages/Orders/Index.tsx", "<h1>Alla ordrar</h1>", "<h1>Dina ordrar</h1>");

            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Dina ordrar");
            await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");
        });

    [Fact]
    public Task A_saved_Solid_page_changes_in_the_browser() =>
        Run<solid::Program>(async page =>
        {
            Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>Alla ordrar</h1>");

            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Alla ordrar");
        });

    [Fact]
    public Task Saved_CSS_changes_the_page_and_nothing_else() =>
        Run<solid::Program>(async page =>
        {
            File.AppendAllText(Path.Combine(_copy, "Pages/Orders/Index.css"), "h1 { color: rgb(1, 2, 3) }");

            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveCSSAsync("color", "rgb(1, 2, 3)");
            await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");
        });

    [Fact]
    public Task An_error_in_the_code_is_shown_until_it_is_corrected() =>
        Run<Program>(async page =>
        {
            Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>Ordrar</h2>");

            await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Pages/Orders/Index.tsx:");
            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Ordrar");

            Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h2>", "<h1>Alla ordrar</h1>");

            await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Alla ordrar");
            await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");
        });

    [Fact]
    public Task A_page_that_can_not_be_rendered_is_shown_when_it_is_corrected() =>
        Run<Program>(
            async page =>
            {
                Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>{orders[99].customer}</h1>");
                // React takes the page away when it fails in the browser.
                await Assertions.Expect(page.Locator("main")).ToHaveCountAsync(0);
                await page.ReloadAsync();

                // The place is the one in the file, and not in what it was built to.
                await Assertions.Expect(page.Locator("pre")).ToContainTextAsync(new System.Text.RegularExpressions.Regex(@"at Index\d* \(Pages/Orders/Index\.tsx:\d+:\d+\)"));

                Save("Pages/Orders/Index.tsx", "<h1>{orders[99].customer}</h1>", "<h1>Alla ordrar</h1>");

                await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Alla ordrar");
            },
            hasProblems: true);

    private void Save(string file, string from, string to)
    {
        var path = Path.Combine(_copy, file);
        var content = File.ReadAllText(path);
        Assert.Contains(from, content);
        File.WriteAllText(path, content.Replace(from, to));
    }

    private async Task Run<T>(Func<IPage, Task> test, bool hasProblems = false) where T : class
    {
        var sample = Published.PathOf<T>();
        foreach (var file in Directory.GetFiles(sample, "*.json").Concat(Directory.GetFiles(Path.Combine(sample, "Pages"), "*", SearchOption.AllDirectories)))
        {
            var target = Path.Combine(_copy, Path.GetRelativePath(sample, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        await using var app = new WebApplicationFactory<T>().WithWebHostBuilder(builder => builder.UseContentRoot(_copy));
        var page = await fixture.Browser.NewPageAsync(new() { BaseURL = BrowserFixture.Start(app) });
        var problems = new List<string>();
        page.PageError += (_, error) => problems.Add(error);
        page.Console += (_, message) =>
        {
            if (message.Type is "error" or "warning" && !message.Location.EndsWith("/favicon.ico:0:0"))
            {
                problems.Add(message.Text);
            }
        };
        await page.GotoAsync("/orders");
        await page.GetByLabel("Sök kund").FillAsync("öster");
        await Assertions.Expect(page.GetByRole(AriaRole.Row)).ToHaveCountAsync(2);

        await test(page);

        Assert.Equal(hasProblems, problems.Count > 0);
        await page.CloseAsync();
    }

    public void Dispose() => Directory.Delete(_copy, recursive: true);
}
