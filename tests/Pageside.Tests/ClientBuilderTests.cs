using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orders;
using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Builds small apps with the npm packages of the sample app, in React unless a test says something else.</summary>
public sealed partial class ClientBuilderTests : IDisposable
{
    private readonly string _app = Directory.CreateTempSubdirectory("pageside-").FullName;

    public ClientBuilderTests() => UsePackages("react");

    public void Dispose() => Files.DeleteFolder(_app);

    [Fact]
    public async Task Gives_a_class_the_same_name_on_the_server_as_in_the_browser()
    {
        // Two files with the same name, and the same class in both.
        foreach (var page in (string[])["Customers", "Orders"])
        {
            Write($"Pages/{page}/Index.module.css", ".list { color: red } .row { color: blue }");
            Write($"Pages/{page}/Index.tsx", """
                'use client'
                import styles from './Index.module.css'
                export default () => <ul className={styles.list}><li className={styles.row} /></ul>
                """);
        }

        var build = await BuildAsync();

        var names = build.Pages.Values.Select(page => ClassNames().Matches(Text(build, page.Styles.Single())).Select(m => m.Groups[1].Value).ToList()).ToList();
        Assert.Equal(4, names.SelectMany(n => n).Distinct().Count());
        foreach (var (page, classes) in build.Pages.Values.Zip(names))
        {
            Assert.All(classes, name => Assert.Contains($"\"{name}\"", Text(build, page.Script!.File)));
            Assert.All(classes, name => Assert.Contains($"\"{name}\"", build.Server[^1].Source));
        }
    }

    [Fact]
    public async Task Gives_an_image_the_same_address_on_the_server_as_in_the_browser()
    {
        Write("Pages/logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" />");
        Write("Pages/Index.tsx", """
            'use client'
            import logo from './logo.svg'
            export default () => <img src={logo} alt="" />
            """);

        var build = await BuildAsync();

        var file = Assert.Single(build.Files.Keys, f => f.StartsWith("logo-"));
        Assert.Contains($"\"/pageside/{file}\"", Text(build, build.Pages["Index"].Script!.File));
        Assert.Contains($"\"/pageside/{file}\"", build.Server[^1].Source);
    }

    [Fact]
    public async Task Short_names_for_folders_work_for_all_kinds_of_files()
    {
        Write("tsconfig.json", """{ "compilerOptions": { "jsx": "react-jsx", "paths": { "@/*": ["./Pages/*"] } } }""");
        Write("Pages/parts/name.ts", "export const name = 'from a folder'");
        Write("Pages/parts/part.module.css", ".part { color: red }");
        Write("Pages/Index.tsx", """
            import { name } from '@/parts/name'
            import styles from '@/parts/part.module.css'
            export default () => <p className={styles.part}>{name}</p>
            """);

        var build = await BuildAsync();

        Assert.Contains("'from a folder'", build.Server[^1].Source);
        Assert.Contains("Pages_parts_part_module_part", build.Server[^1].Source);
        Assert.Contains(".Pages_parts_part_module_part{", Text(build, build.Pages["Index"].Styles.Single()));
    }

    [Fact]
    public async Task An_address_in_CSS_that_starts_with_a_slash_is_a_file_in_wwwroot()
    {
        Write("Pages/Index.css", "body { background: url(/images/logo.png) }");
        Write("Pages/Index.tsx", "import './Index.css'\nexport default () => <p />");

        var build = await BuildAsync();

        Assert.Contains("url(/images/logo.png)", Text(build, build.Pages["Index"].Styles.Single()));
    }

    [Fact]
    public async Task Only_what_starts_with_use_client_is_for_the_browser()
    {
        Write("Pages/parts/Counter.css", "button { color: red }");
        Write("Pages/parts/Counter.tsx", """
            // A comment can come first.
            'use client'
            import { useState } from 'react'
            import { Label } from './Label.tsx'
            import './Counter.css'
            export function Counter({ start }: { start: number }) {
              const [count, setCount] = useState(start)
              return <button onClick={() => setCount(count + 1)}><Label text="in the browser" /> {count}</button>
            }
            """);
        Write("Pages/parts/Label.tsx", "export const Label = ({ text }: { text: string }) => <b>{text}</b>");
        Write("Pages/Index.css", "p { color: blue }");
        Write("Pages/Index.tsx", """
            import { Counter } from './parts/Counter.tsx'
            import { Label } from './parts/Label.tsx'
            import './Index.css'
            export default () => <p><Label text="on the server" /><Counter start={3} /></p>
            """);
        Write("Pages/Text.tsx", "export default () => <p>Only text</p>");
        Write("Pages/All.tsx", "'use client'\nimport { Counter } from './parts/Counter.tsx'\nexport default () => <Counter start={1} />");

        var build = await BuildAsync();

        Assert.Null(build.Pages["Index"].Script);
        Assert.Null(build.Pages["Text"].Script);
        Assert.Empty(build.Pages["Text"].Styles);
        // The CSS of an island comes with the page, so that it is there from the start.
        var styles = string.Concat(build.Pages["Index"].Styles.Select(s => Text(build, s)));
        Assert.Contains("p{color:blue}", styles);
        Assert.Contains("button{color:red}", styles);
        var island = Assert.Single(build.Islands);
        Assert.Equal("parts.Counter", island.Key);
        Assert.NotNull(build.Pages["All"].Script);
        var scripts = string.Concat(build.Files.Keys.Where(f => f.EndsWith(".js")).Select(f => Text(build, f)));
        Assert.Contains("in the browser", scripts);
        Assert.DoesNotContain("on the server", scripts);
        Assert.DoesNotContain("Only text", scripts);
    }

    [Theory]
    [InlineData("export default () => <p onClick={() => {}} />", "onClick", "Pages/Index.tsx(1,25)")]
    [InlineData("import { useState } from 'react'\nexport default function Index() {\n  const [name] = useState('')\n  return <p>{name}</p>\n}", "useState", "Pages/Index.tsx(1,10)")]
    [InlineData("import { Part } from './Part.tsx'\nexport default () => <Part />", "useEffect", "Pages/Part.tsx(1,10)")]
    [InlineData("import { useMenu } from '@pageside/headless/react'\nexport default () => <button {...useMenu().button} />", "useMenu", "Pages/Index.tsx(1,10)")]
    [InlineData("import { Button } from './Button.tsx'\nexport default () => <Button onClick={() => {}} />", "onClick", "Pages/Index.tsx(2,30)")]
    [InlineData("import { Button } from './Button.tsx'\nfunction save() {}\nexport default () => <Button onClick={save} />", "onClick", "Pages/Index.tsx(3,30)")]
    [InlineData("import { Button } from './Button.tsx'\nimport { save } from './Button.tsx'\nexport default () => <Button onClick={save} />", "onClick", "Pages/Index.tsx(3,30)")]
    [InlineData("export default () => <form action={() => {}} />", "action", "Pages/Index.tsx(1,28)")]
    [InlineData("const save = async (data: FormData) => {}\nexport default () => <form><button formAction={save} /></form>", "formAction", "Pages/Index.tsx(2,36)")]
    public async Task What_would_do_nothing_is_an_error(string page, string what, string place)
    {
        Write("Pages/Part.tsx", "import { useEffect } from 'react'\nexport function Part() {\n  useEffect(() => {})\n  return <p />\n}");
        Write("Pages/Button.tsx", "export const Button = (props: React.ComponentProps<'button'>) => <button {...props} />\nexport function save() {}");
        Write("Pages/Index.tsx", page);
        AddHeadless();

        var e = await Assert.ThrowsAsync<ClientBuildException>(BuildAsync);

        Assert.StartsWith($"{place}: error : '{what}' does nothing here, since this file only runs on the server. Write 'use client' at the top", e.ForMSBuild);

        // With the mark, it is as it should be.
        foreach (var file in (string[])["Pages/Index.tsx", "Pages/Part.tsx"])
        {
            Write(file, "'use client'\n" + File.ReadAllText(Path.Combine(_app, file)));
        }

        Assert.NotNull((await BuildAsync()).Pages["Index"].Script);
    }

    [Theory]
    // The action is an address.
    [InlineData("const save = '/save'\nexport default () => <form action={save} />")]
    // Nothing is given to the component here, so it has nothing to pass on.
    [InlineData("const Save = (props: { onClick?: () => void }) => <Button onClick={props.onClick} />\nexport default () => <Save />")]
    // The component calls these while it is rendered.
    [InlineData("const Row = (props: { onRow: (row: number) => string }) => <p className={props.onRow(1)} />\nexport default () => <Row onRow={row => `row-${row}`} />")]
    // It isn't a function.
    [InlineData("const Product = (props: { onSale: boolean }) => <p>{props.onSale ? 'Sale' : ''}</p>\nexport default () => <Product onSale={true} />")]
    public async Task What_does_something_on_the_server_is_not_an_error(string page)
    {
        Write("Pages/Button.tsx", "export const Button = (props: React.ComponentProps<'button'>) => <button {...props} />");
        Write("Pages/Index.tsx", $"import {{ Button }} from './Button.tsx'\n{page}");

        Assert.Null((await BuildAsync()).Pages["Index"].Script);
    }

    [Theory]
    [InlineData("appsettings.json", "import settings from '../appsettings.json'", "settings.Name")]
    [InlineData("appsettings.Production.json", "import { Name } from \"../appsettings.Production.json\"", "Name")]
    public async Task The_settings_of_the_app_are_not_for_the_browser(string file, string import, string name)
    {
        Write(file, """{ "Name": "Orders", "Password": "secret" }""");
        Write("Pages/Part.tsx", $"'use client'\n{import}\nexport const Part = () => <p>{{{name}}}</p>");
        Write("Pages/Index.tsx", "import { Part } from './Part.tsx'\nexport default () => <Part />");

        var e = await Assert.ThrowsAsync<ClientBuildException>(BuildAsync);

        Assert.StartsWith($"Pages/Part.tsx(2,22): error : Everyone could read '{file}', since this file runs in the browser.", e.ForMSBuild);

        // The server can read them, and other files are for everyone.
        Write("Pages/Part.tsx", $"{import}\nexport const Part = () => <p>{{{name}}}</p>");
        Assert.Null((await BuildAsync()).Pages["Index"].Script);
        Write("Pages/colors.json", """{ "red": "#f00" }""");
        Write("Pages/Part.tsx", "'use client'\nimport colors from './colors.json'\nexport const Part = () => <p>{colors.red}</p>");
        Assert.Single((await BuildAsync()).Islands);
    }

    [Fact]
    public async Task Says_which_package_the_components_are_in()
    {
        Write("Pages/Index.tsx", "'use client'\nimport { useMenu } from '@pageside/headless/react'\nexport default () => <button {...useMenu().button} />");

        var e = await Assert.ThrowsAsync<ClientBuildException>(BuildAsync);

        Assert.StartsWith("Pages/Index.tsx(2,25): error : The components are in the package Pageside.Headless.", e.ForMSBuild);
        AddHeadless();
        Assert.NotNull((await BuildAsync()).Pages["Index"].Script);
    }

    [Theory]
    [InlineData("onSave={() => {}}", "'onSave', since it is a function")]
    [InlineData("onSave={<b />}", "'onSave', since it is an element")]
    [InlineData("onSave={{ from: new Date(0) }}", "'from', since it is a Date")]
    [InlineData("onSave={[null, 1.5, '</script>', { from: undefined }]}", null)]
    public async Task What_is_for_the_browser_is_only_given_data(string given, string? message)
    {
        Write("Pages/Part.tsx", "'use client'\nexport const Part = (props: { onSave: any }) => <p>{typeof props.onSave}</p>");
        Write("Pages/Index.tsx", $"import {{ Part }} from './Part.tsx'\nexport default () => <main><Part {given} /></main>");
        var build = await BuildAsync();
        using var renderer = new PageRenderer(Options.Create(new JavaScriptOptions()), NullLogger<PageRenderer>.Instance);

        var render = renderer.RenderAsync(build.Server, "Index", "{}", "en", TestContext.Current.CancellationToken);

        if (message is null)
        {
            var (html, islands) = await render;
            Assert.Contains("""data-props="{&quot;onSave&quot;:[null,1.5,&quot;""", html);
            Assert.Contains("<p>object</p></pageside-island></main>", html);
            Assert.Equal(["Part"], islands);
        }
        else
        {
            Assert.Contains($"<Part> can't be given {message}.", (await Assert.ThrowsAsync<PageRenderException>(() => render)).Message);
        }
    }

    [Fact]
    public async Task A_page_that_is_saved_while_it_is_built_has_another_version_the_next_time()
    {
        Write("Pages/Part.tsx", "'use client'\nexport const Part = () => <b>part</b>");
        Write("Pages/Index.tsx", "import { Part } from './Part.tsx'\nexport default () => <p>before <Part /></p>");
        var builder = new ClientBuilder(_app, isDevelopment: true);

        var building = builder.BuildAsync();
        // It is written when what the server has is done, but not what the browser gets.
        while (!File.Exists(Path.Combine(_app, "node_modules/.pageside/development/.islands/Part.js")) && !building.IsCompleted)
        {
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }

        Write("Pages/Index.tsx", "import { Part } from './Part.tsx'\nexport default () => <p>after <Part /></p>");
        var (first, next) = (await building, await builder.BuildAsync());

        Assert.Contains("before", first.Server[^1].Source);
        Assert.Contains("after", next.Server[^1].Source);
        Assert.NotEqual(first.Pages["Index"].Version, next.Pages["Index"].Version);
        Assert.Equal(next.Pages["Index"].Version, (await builder.BuildAsync()).Pages["Index"].Version);
    }

    [Fact]
    public async Task React_is_only_built_once_during_development()
    {
        Write("Pages/Part.tsx", "'use client'\nexport const Part = (props: { text: string }) => <b>{props.text}</b>");
        Write("Pages/Index.tsx", "import { Part } from './Part.tsx'\nexport default (props: { text: string }) => <p>before <Part text={props.text} /></p>");
        var builder = new ClientBuilder(_app, isDevelopment: true);
        using var renderer = new PageRenderer(Options.Create(new JavaScriptOptions()), NullLogger<PageRenderer>.Instance);

        var first = await builder.BuildAsync();
        Write("Pages/Index.tsx", "import { Part } from './Part.tsx'\nexport default (props: { text: string }) => <p>after <Part text={props.text} /></p>");
        var next = await builder.BuildAsync();

        Assert.Same(first.Server[0], next.Server[0]);
        Assert.InRange(next.Server[^1].Source.Length, 0, next.Server[0].Source.Length / 4);
        Assert.Contains("<p>before <pageside-island ", await RenderAsync(first));
        Assert.Contains("<p>after <pageside-island ", await RenderAsync(next));

        async Task<string> RenderAsync(ClientBuild build) =>
            (await renderer.RenderAsync(build.Server, "Index", """{"text":"x"}""", "en", TestContext.Current.CancellationToken)).Html;
    }

    [Fact]
    public async Task Packages_are_only_built_again_during_development_when_the_pages_use_something_new()
    {
        // What npm doesn't have would be taken away from other folders.
        Write("node_modules/@pageside/parts/package.json", """{ "sideEffects": false }""");
        Write("node_modules/@pageside/parts/index.js", "import { createElement } from 'react'; export const A = () => createElement('i', null, 'part a'); export const B = () => createElement('i', null, 'part b')");
        Write("Pages/Index.tsx", "'use client'\nimport { A } from '@pageside/parts'\nexport default () => <p>before <A /></p>");
        var builder = new ClientBuilder(_app, isDevelopment: true);
        using var renderer = new PageRenderer(Options.Create(new JavaScriptOptions()), NullLogger<PageRenderer>.Instance);

        var first = await builder.BuildAsync();
        Write("Pages/Index.tsx", "'use client'\nimport { A } from '@pageside/parts'\nexport default () => <p>after <A /></p>");
        var next = await builder.BuildAsync();

        Assert.Equal(3, next.Server.Count);
        Assert.Same(first.Server[1], next.Server[1]);
        Assert.DoesNotContain("part a", next.Server[^1].Source);
        Assert.DoesNotContain("part b", next.Server[1].Source);
        Assert.Contains("<p>after <i>part a</i></p>", await RenderAsync(next));

        Write("Pages/Index.tsx", "'use client'\nimport { A, B } from '@pageside/parts'\nexport default () => <p><A /><B /></p>");
        var last = await builder.BuildAsync();

        Assert.NotSame(first.Server[1], last.Server[1]);
        Assert.Contains("<p><i>part a</i><i>part b</i></p>", await RenderAsync(last));
        // The page that is open has them already, and must not get another copy of React.
        Assert.Equal(PackagesIn(first), PackagesIn(next));
        Assert.Equal(PackagesIn(first), PackagesIn(last));

        static string PackagesIn(ClientBuild build)
        {
            var file = Assert.Single(build.Files.Keys, f => f.StartsWith("node_modules-", StringComparison.Ordinal) && f.EndsWith(".js", StringComparison.Ordinal));
            Assert.Contains("part b", Text(build, file));
            Assert.Contains(file, build.Pages["Index"].Script!.Imports);
            return file;
        }

        async Task<string> RenderAsync(ClientBuild build) => (await renderer.RenderAsync(build.Server, "Index", "{}", "en", TestContext.Current.CancellationToken)).Html;
    }

    [Fact]
    public async Task A_published_app_has_the_code_for_the_server_and_can_make_it_again()
    {
        Write("Pages/Index.tsx", "export default (props: { text: string }) => <p>{props.text}</p>");
        var folder = Path.Combine(_app, "published");
        using var renderer = new PageRenderer(Options.Create(new JavaScriptOptions()), NullLogger<PageRenderer>.Instance);

        (await BuildAsync()).Save(folder);

        var code = Assert.Single(Directory.GetFiles(folder, "server.*.bin"));
        Assert.Contains("<p>x</p>", await RenderAsync());
        // Such as when the app has a newer version of the engine.
        File.Delete(code);
        Assert.Contains("<p>x</p>", await RenderAsync());

        async Task<string> RenderAsync() =>
            (await renderer.RenderAsync(ClientBuild.Load(folder).Server, "Index", """{"text":"x"}""", "en", TestContext.Current.CancellationToken)).Html;
    }

    [Fact]
    public async Task A_published_app_starts_when_its_pages_have_nothing_for_browsers()
    {
        Write("Pages/Orders/Index.tsx", "export default (props: { orders: unknown[] }) => <p>{props.orders.length} orders</p>");
        var folder = Path.Combine(_app, "published");
        (await BuildAsync()).Save(Path.Combine(folder, ClientBuild.Folder));
        // dotnet publish only copies files, so an empty folder is not there afterwards.
        Directory.Delete(Path.Combine(folder, ClientBuild.Folder, ClientBuild.FilesFolder));

        await using var app = await StartAsync(folder);

        Assert.Contains(" orders</p>", await app.GetTestClient().GetStringAsync("/", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_published_app_loads_its_pages_before_somebody_opens_them()
    {
        Write("Pages/Orders/Index.tsx", "console.log('The page is loaded')\nexport default (props: { orders: unknown[] }) => <p>{props.orders.length} orders</p>");
        var folder = Path.Combine(_app, "published");
        (await BuildAsync()).Save(Path.Combine(folder, ClientBuild.Folder));
        using var log = new WaitsFor("The page is loaded");

        await using var app = await StartAsync(folder, log: log);

        await log.Written.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("gzip, deflate, br, zstd", "br", false)]
    [InlineData("gzip, deflate, br, zstd", "br", true)]
    [InlineData("gzip, deflate", "gzip", false)]
    [InlineData("br;q=0, GZIP", "gzip", true)]
    [InlineData("deflate", null, false)]
    [InlineData(null, null, true)]
    public async Task A_published_app_sends_JavaScript_and_CSS_compressed_to_browsers_that_know_how(string? accepted, string? expected, bool isShared)
    {
        Write("Pages/Orders/Index.css", string.Concat(Enumerable.Range(0, 50).Select(i => $".row-{i} {{ color: red }}\n")));
        Write("Pages/Orders/Index.tsx", """
            'use client'
            import './Index.css'
            import logo from './logo.png'
            export default () => <img src={logo} alt="" />
            """);
        // As small as it gets, like most images.
        var image = new byte[1000];
        new Random(1).NextBytes(image);
        File.WriteAllBytes(Path.Combine(_app, "Pages/Orders/logo.png"), image);
        var folder = Path.Combine(_app, "published");
        var build = await BuildAsync();
        build.Save(Path.Combine(folder, ClientBuild.Folder));
        await using var app = await StartAsync(folder, isShared ? Path.Combine(_app, "shared") : null);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Encoding", accepted);

        var html = await client.GetStringAsync("/", TestContext.Current.CancellationToken);
        // The script for errors is in Pageside itself, and the others are in a folder.
        var files = build.Files.Keys.Append(ErrorScript().Match(html).Value).ToList();

        Assert.All((string[])[".js", ".css", ".png"], extension => Assert.Contains(files, f => f.EndsWith(extension)));
        foreach (var file in files)
        {
            using var response = await client.GetAsync($"/pageside/{file}", TestContext.Current.CancellationToken);
            var sent = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(file.EndsWith(".png") ? [] : expected is null ? [] : [expected], response.Content.Headers.ContentEncoding);
            Assert.Equal(sent.Length, response.Content.Headers.ContentLength);
            Assert.Equal(["Accept-Encoding"], response.Headers.Vary);
            Assert.Equal(file[file.LastIndexOf('.')..] switch { ".js" => "text/javascript", ".css" => "text/css", _ => "image/png" }, response.Content.Headers.ContentType?.MediaType);
            var content = await ReadAsync(sent, response.Content.Headers.ContentEncoding.SingleOrDefault());
            if (build.Files.TryGetValue(file, out var built))
            {
                Assert.Equal(built, content);
            }
            else
            {
                Assert.Contains("unhandledrejection", Encoding.UTF8.GetString(content));
            }
        }

        static async Task<byte[]> ReadAsync(byte[] sent, string? encoding)
        {
            var from = new MemoryStream(sent);
            await using Stream stream = encoding switch { "br" => new BrotliStream(from, CompressionMode.Decompress), "gzip" => new GZipStream(from, CompressionMode.Decompress), _ => from };
            var content = new MemoryStream();
            await stream.CopyToAsync(content, TestContext.Current.CancellationToken);
            return content.ToArray();
        }
    }

    [GeneratedRegex("errors-[0-9a-f]+\\.js")]
    private static partial Regex ErrorScript();

    /// <summary>Starts an app from a folder that it has been published to. It has one page.</summary>
    private static async Task<WebApplication> StartAsync(string folder, string? shared = null, ILoggerProvider? log = null)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = folder, EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        if (log is not null)
        {
            builder.Logging.AddProvider(log);
        }

        builder.Services.AddPageside(options => options.SharedPath = shared);
        builder.Services.AddPagesideJavaScript();
        var app = builder.Build();
        app.UsePageside();
        app.MapBrowserErrors();
        app.MapPage("/", () => new OrdersIndex([]));
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    /// <summary>Tells when something has been written to the log.</summary>
    private sealed class WaitsFor(string message) : ILoggerProvider, ILogger
    {
        private readonly TaskCompletionSource _written = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Written => _written.Task;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception) == message)
            {
                _written.TrySetResult();
            }
        }

        public ILogger CreateLogger(string categoryName) => this;

        public bool IsEnabled(LogLevel logLevel) => true;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task Only_builds_pages_from_files_with_a_default_export()
    {
        Write("Pages/Index.tsx", "import { Button } from './Button.tsx'\nexport default () => <Button />");
        Write("Pages/Button.tsx", "export const Button = () => <button />");

        var build = await BuildAsync();

        Assert.Equal(["Index"], build.Pages.Keys);
    }

    [Fact]
    public async Task Preact_can_be_there_in_place_of_React()
    {
        UsePackages("preact");
        // As packages from npm often are.
        Write("old.cjs", "const { useId } = require('react')\nexports.Old = () => require('react').createElement('b', { id: useId() })");
        Write("Pages/Part.tsx", """
            'use client'
            import { useId, useState } from 'react'
            import { useRef } from 'preact/hooks'
            import { Old } from '../old.cjs'
            export function Part({ text }: { text: string }) {
              const [count] = useState(useRef(1).current)
              return <i id={useId()} className="part">{text}{count}<Old /></i>
            }
            """);
        Write("Pages/Index.tsx", """
            import { Part } from './Part.tsx'
            const Icon = () => <g><title>Rain</title></g>
            export default ({ text }: { text: string }) => <main>
              <title>{text} today</title>
              <svg><title>Sun</title><Icon /></svg>
              <Part text={text} />
              <meta name="description" content={text} />
              <Part text="b" />
            </main>
            """);
        var build = await BuildAsync();
        using var renderer = new PageRenderer(Options.Create(new JavaScriptOptions()), NullLogger<PageRenderer>.Instance);

        var (html, islands) = await renderer.RenderAsync(build.Server, "Index", """{"text":"<a>"}""", "en", TestContext.Current.CancellationToken);

        Assert.Equal(["Part"], islands);
        Assert.StartsWith("""<html lang="en"><head><title>&lt;a> today</title><meta name="description" content="&lt;a>"/></head><body><main><svg><title>Sun</title><g><title>Rain</title></g></svg><pageside-island """, html);
        Assert.Contains("""<i id="i0--0" class="part">&lt;a>1<b id="i0--1"></b></i></pageside-island>""", html);
        Assert.Contains("""<i id="i1--0" class="part">b1<b id="i1--1"></b></i></pageside-island></main></body></html>""", html);
    }

    [Fact]
    public async Task An_app_without_React_is_told_that_it_needs_it()
    {
        Write("package.json", """{ "dependencies": {} }""");
        Write("package-lock.json", """{ "lockfileVersion": 3, "requires": true, "packages": { "": {} } }""");
        Write("Pages/Index.tsx", "export default () => <p />");

        var e = await Assert.ThrowsAsync<ClientBuildException>(BuildAsync);

        Assert.Contains("package.json doesn't have react-dom", e.Message);
    }

    [Fact]
    public async Task An_app_can_be_in_a_folder_that_a_link_leads_to()
    {
        Write("Pages/Index.module.css", ".list { color: red }");
        Write("Pages/Index.tsx", """
            import styles from './Index.module.css'
            export default () => <ul className={styles.list} />
            """);
        var link = $"{_app}-link";
        try
        {
            Directory.CreateSymbolicLink(link, Path.GetDirectoryName(_app)!);
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            Assert.Skip("Only an administrator can make links on Windows, or somebody who has turned on Developer Mode.");
        }

        try
        {
            var builder = new ClientBuilder(Path.Combine(link, Path.GetFileName(_app)), isDevelopment: true);

            var build = await builder.BuildAsync();

            Assert.Equal(["Index"], build.Pages.Keys);
            Assert.Equal([Path.Combine(Files.WithoutLinks(_app), "Pages")], builder.Sources.Select(file => Path.GetDirectoryName(Path.GetFullPath(file))).Distinct());
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Theory]
    [InlineData("export default () => <p>\n  </h1>", "Pages/Index.tsx(2,3): error")]
    [InlineData("import './missing.ts'\nexport default () => <p />", "Pages/Index.tsx(1,8): error")]
    [InlineData("import 'missing'\nexport default () => <p />", "Pages/Index.tsx(1,8): error")]
    [InlineData("import 'fs'\nexport default () => <p />", "Pages/Index.tsx(1,8): error : 'fs' can't be found. It is a part of Node.")]
    public async Task Says_where_an_error_is(string page, string place)
    {
        Write("Pages/Index.tsx", page);

        var e = await Assert.ThrowsAsync<ClientBuildException>(BuildAsync);

        Assert.StartsWith(place, e.ForMSBuild);
    }

    private async Task<ClientBuild> BuildAsync()
    {
        var builder = new ClientBuilder(_app, isDevelopment: false);
        return await builder.BuildAsync();
    }

    /// <summary>Does what Pageside.Headless.targets does when an app is built.</summary>
    private void AddHeadless()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "headless")))
        {
            Write($"node_modules/@pageside/headless/{Path.GetFileName(file)}", File.ReadAllText(file));
        }
    }

    private void UsePackages(string library)
    {
        foreach (var file in (string[])["package.json", "package-lock.json"])
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, library, file), Path.Combine(_app, file), overwrite: true);
        }
    }

    private void Write(string file, string content)
    {
        var path = Path.Combine(_app, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Text(ClientBuild build, string file) => Encoding.UTF8.GetString(build.Files[file]);

    [GeneratedRegex(@"\.([\w-]+)\{")]
    private static partial Regex ClassNames();
}
