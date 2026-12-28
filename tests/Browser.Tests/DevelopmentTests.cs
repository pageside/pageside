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
    public Task A_saved_Solid_page_changes_in_the_browser_and_keeps_its_state() =>
        Run<solid::Program>(async page =>
        {
            await page.EvaluateAsync("window.isSamePage = true");
            Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>Alla ordrar</h1>");

            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Alla ordrar");
            await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");
            await Assertions.Expect(page.GetByRole(AriaRole.Row)).ToHaveCountAsync(2);

            Save("Pages/Orders/Index.tsx", "<h1>Alla ordrar</h1>", "<h1>Dina ordrar</h1>");

            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Dina ordrar");
            await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");
            Assert.True(await page.EvaluateAsync<bool>("window.isSamePage === true"));
        });

    [Fact]
    public Task A_Solid_component_with_new_code_starts_from_the_beginning() =>
        Run<solid::Program>(async page =>
        {
            await page.EvaluateAsync("window.isSamePage = true");
            Save("Pages/Orders/Index.tsx", "createSignal('')", "createSignal('ber')");

            await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("ber");
            Assert.True(await page.EvaluateAsync<bool>("window.isSamePage === true"));
        });

    [Fact]
    public Task Changes_reach_a_React_page_that_only_the_server_has() => ChangeHome<Program>("useState('')", "useState('ber')");

    [Fact]
    public Task Changes_reach_a_Solid_page_that_only_the_server_has() => ChangeHome<solid::Program>("createSignal('')", "createSignal('ber')");

    private Task ChangeHome<T>(string state, string otherState) where T : class => Run<T>(async page =>
    {
        await page.GotoAsync("/");
        await page.GetByLabel("Kund").FillAsync("öster");
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        await page.EvaluateAsync("window.isSamePage = true");

        // What is in the browser is replaced there, and keeps its state.
        Save("Pages/Home/Search.tsx", "Kund</label>", "Vem</label>");

        await Assertions.Expect(page.GetByLabel("Vem")).ToHaveValueAsync("öster");
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
        Assert.True(await page.EvaluateAsync<bool>("window.isSamePage === true"));

        // The rest comes from the server again.
        Save("Pages/Home/Index.tsx", "<h1>Översikt</h1>", "<h1>Hem</h1>");

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Hem");
        Assert.False(await page.EvaluateAsync<bool>("window.isSamePage === true"));
        // React only sees what is typed after it has taken over. Firefox may have put back what was in the field, so it is something else.
        await page.WaitForLoadStateAsync(LoadState.Load);
        await page.GetByLabel("Vem").FillAsync("nor");
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);

        Save("Pages/Home/Search.tsx", state, otherState);
        await Assertions.Expect(page.GetByLabel("Vem")).ToHaveValueAsync(typeof(T) == typeof(Program) ? "nor" : "ber");

        // This one has nothing for the browser at all.
        await page.GotoAsync("/orders/3");
        Save("Pages/Orders/Details.tsx", "<h1>Order", "<h1>Ordern");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Ordern 3");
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
    public Task What_a_file_beside_the_page_remembers_is_kept() =>
        Run<Program>(
            async page =>
            {
                await page.GetByRole(AriaRole.Heading).ClickAsync();
                await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Klick 1");

                Save("Pages/Orders/Index.tsx", "Klick {", "Antal {");

                await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Antal 1");
                await page.GetByRole(AriaRole.Heading).ClickAsync();
                await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Antal 2");
            },
            prepare: () =>
            {
                File.WriteAllText(Path.Combine(_copy, "Pages/Orders/clicks.ts"), "let count = 0\nexport const add = () => ++count\nexport const get = () => count\n");
                Save("Pages/Orders/Index.tsx", "import './Index.css'", "import './Index.css'\nimport { add, get } from './clicks.ts'");
                Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1 onClick={() => show(add())}>Klick {get()}</h1>");
                Save("Pages/Orders/Index.tsx", "const [filter, setFilter] = useState('')", "const [filter, setFilter] = useState('')\n  const [, show] = useState(0)");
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

    private async Task Run<T>(Func<IPage, Task> test, bool hasProblems = false, Action? prepare = null) where T : class
    {
        var sample = Published.PathOf<T>();
        foreach (var file in Directory.GetFiles(sample, "*.json").Concat(Directory.GetFiles(Path.Combine(sample, "Pages"), "*", SearchOption.AllDirectories))
            // The build has put them there.
            .Concat(Directory.GetFiles(Path.Combine(sample, "node_modules/@pageside/headless"))))
        {
            var target = Path.Combine(_copy, Path.GetRelativePath(sample, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        prepare?.Invoke();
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
