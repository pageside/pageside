using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Playwright;
using Pageside.Build;

namespace Browser.Tests;

/// <summary>Changes the files of a page while the app is running, in a copy of the sample app.</summary>
public sealed class DevelopmentTests(BrowserFixture fixture) : IDisposable
{
    private readonly string _copy = Directory.CreateTempSubdirectory("pageside").FullName;

    public static TheoryData<string> Libraries => ["React", "Preact"];

    [Theory, MemberData(nameof(Libraries))]
    public Task A_saved_page_changes_in_the_browser_and_keeps_its_state(string library) =>
        Run(library, async page =>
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

    [Theory, MemberData(nameof(Libraries))]
    public Task A_change_that_is_taken_back_changes_in_the_browser_too(string library) =>
        Run(
            library,
            async page =>
            {
                // The browser only runs a file with the same name once, so what comes back has to have another name.
                for (var i = 0; i < 2; i++)
                {
                    Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>Alla ordrar</h1>");
                    await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Alla ordrar");
                    Save("Pages/Orders/Index.tsx", "<h1>Alla ordrar</h1>", "<h1>Ordrar</h1>");
                    await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Ordrar");
                }

                // The page is one that the browser hasn't had, since something else in it has changed, but the component is.
                Save("Pages/Orders/Text.tsx", "Hej", "Hopp");
                await Assertions.Expect(page.GetByTestId("text")).ToHaveTextAsync("Hopp");
                Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>Alla ordrar</h1>");
                await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Alla ordrar");
                Save("Pages/Orders/Text.tsx", "Hopp", "Hej");
                await Assertions.Expect(page.GetByTestId("text")).ToHaveTextAsync("Hej");
                await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");

                await page.GotoAsync("/");
                await page.GetByLabel("Kund").FillAsync("öster");
                Save("Pages/Home/Search.tsx", "Kund</label>", "Vem</label>");
                await Assertions.Expect(page.GetByLabel("Vem")).ToHaveValueAsync("öster");
                Save("Pages/Home/Search.tsx", "Vem</label>", "Kund</label>");
                await Assertions.Expect(page.GetByLabel("Kund")).ToHaveValueAsync("öster");
            },
            prepare: () =>
            {
                File.WriteAllText(Path.Combine(_copy, "Pages/Orders/Text.tsx"), "export const Text = () => <p data-testid=\"text\">Hej</p>\n");
                Save("Pages/Orders/Index.tsx", "import './Index.css'", "import './Index.css'\nimport { Text } from './Text.tsx'");
                Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>Ordrar</h1><Text />");
            });

    [Theory, MemberData(nameof(Libraries))]
    public Task Changes_reach_a_page_that_only_the_server_has(string library) => Run(library, async page =>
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

        // The state starts over when its first value is another. The page isn't left until the change is there, since Firefox says that
        // it is an error when a file is still on its way.
        Save("Pages/Home/Search.tsx", "useState('')", "useState('ber')");
        await Assertions.Expect(page.GetByLabel("Vem")).ToHaveValueAsync("ber");

        // This one has nothing for the browser at all.
        await page.GotoAsync("/orders/3");
        Save("Pages/Orders/Details.tsx", "<h1>Order", "<h1>Ordern");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Ordern 3");
    });

    [Theory, MemberData(nameof(Libraries))]
    public Task Saved_CSS_changes_the_page_and_nothing_else(string library) =>
        Run(library, async page =>
        {
            File.AppendAllText(Path.Combine(_copy, "Pages/Orders/Index.css"), "h1 { color: rgb(1, 2, 3) }");

            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveCSSAsync("color", "rgb(1, 2, 3)");
            await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");
        });

    [Theory, MemberData(nameof(Libraries))]
    public Task A_new_class_from_Tailwind_gets_its_CSS_when_the_page_is_saved(string library) =>
        Run(
            library,
            async page =>
            {
                await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveCSSAsync("padding-top", "12px");

                Save("Pages/Orders/Index.tsx", "pt-3", "pt-5");

                await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveCSSAsync("padding-top", "20px");
                await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");

                // On a page that only the server has, an island keeps its state too.
                await page.GotoAsync("/");
                await page.GetByLabel("Kund").FillAsync("öster");
                Save("Pages/Home/Search.tsx", "<label", "<label className=\"pt-7\"");
                await Assertions.Expect(page.GetByText("Kund", new() { Exact = true })).ToHaveCSSAsync("padding-top", "28px");
                await Assertions.Expect(page.GetByLabel("Kund")).ToHaveValueAsync("öster");

                Save("Pages/Home/Index.tsx", "<h1>", "<h1 className=\"pt-9\">");
                await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveCSSAsync("padding-top", "36px");

                // The plugins of PostCSS can be the app's own.
                Save("postcss.config.mjs", "{} }", "{}, './own.mjs': {} }");
                await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveCSSAsync("padding-top", "40px");
                Save("own.mjs", "40px", "44px");
                await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveCSSAsync("padding-top", "44px");
            },
            prepare: () =>
            {
                Save("package.json", "\"devDependencies\": {", "\"devDependencies\": { \"tailwindcss\": \"4.3.5\", \"@tailwindcss/postcss\": \"4.3.5\", \"postcss\": \"8.5.35\",");
                File.WriteAllText(Path.Combine(_copy, "postcss.config.mjs"), "export default { plugins: { '@tailwindcss/postcss': {} } }");
                File.WriteAllText(
                    Path.Combine(_copy, "own.mjs"),
                    "export default () => ({ postcssPlugin: 'own', OnceExit: root => root.walkRules('.pt-9', rule => { rule.first.value = '40px' }) })");
                File.WriteAllText(Path.Combine(_copy, "Pages/app.css"), "@import 'tailwindcss/theme';\n@import 'tailwindcss/utilities';\n");
                Save("Pages/Orders/Index.tsx", "import './Index.css'", "import '../app.css'\nimport './Index.css'");
                Save("Pages/Orders/Index.tsx", "<h1>", "<h1 className=\"pt-3\">");
                File.WriteAllText(Path.Combine(_copy, "Pages/Home/Index.tsx"), "import '../app.css'\n" + File.ReadAllText(Path.Combine(_copy, "Pages/Home/Index.tsx")));
            });

    [Theory, MemberData(nameof(Libraries))]
    public Task What_a_file_beside_the_page_remembers_is_kept(string library) =>
        Run(
            library,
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

    [Theory, MemberData(nameof(Libraries))]
    public Task An_error_in_the_code_is_shown_until_it_is_corrected(string library) =>
        Run(library, async page =>
        {
            Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>Ordrar</h2>");

            await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Pages/Orders/Index.tsx:");
            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Ordrar");

            Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h2>", "<h1>Alla ordrar</h1>");

            await Assertions.Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Alla ordrar");
            await Assertions.Expect(page.GetByLabel("Sök kund")).ToHaveValueAsync("öster");
        });

    [Theory, MemberData(nameof(Libraries))]
    public Task A_page_that_can_not_be_rendered_is_shown_when_it_is_corrected(string library) =>
        Run(
            library,
            async page =>
            {
                var isTold = new TaskCompletionSource();
                page.PageError += (_, _) => isTold.TrySetResult();
                Save("Pages/Orders/Index.tsx", "<h1>Ordrar</h1>", "<h1>{orders[99].customer}</h1>");
                await isTold.Task.WaitAsync(TimeSpan.FromSeconds(10));
                // A file that is saved while the pages are built can get to the browser one build before the server has it.
                for (var attempt = 0; (await page.ReloadAsync())!.Ok && attempt < 50; attempt++)
                {
                    await Task.Delay(100, TestContext.Current.CancellationToken);
                }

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

    private async Task Run(string library, Func<IPage, Task> test, bool hasProblems = false, Action? prepare = null)
    {
        Published.Copy(library, _copy);
        prepare?.Invoke();
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseContentRoot(_copy));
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
        // The app is built first. That takes a few seconds, but GitHub's Macs with Intel have needed more than the 30 that Playwright waits.
        await page.GotoAsync("/orders", new() { Timeout = 120_000 });
        await page.GetByLabel("Sök kund").FillAsync("öster");
        await Assertions.Expect(page.GetByRole(AriaRole.Row)).ToHaveCountAsync(2);

        await test(page);

        if (hasProblems)
        {
            Assert.NotEmpty(problems);
        }
        else
        {
            Assert.Empty(problems);
        }

        await page.CloseAsync();
    }

    public void Dispose() => Files.DeleteFolder(_copy);
}
