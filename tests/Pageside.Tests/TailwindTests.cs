using System.Text;
using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Builds small apps that have Tailwind.</summary>
public sealed class TailwindTests : IDisposable
{
    private readonly string _app = Directory.CreateTempSubdirectory("pageside-").FullName;

    public TailwindTests()
    {
        foreach (var file in (string[])["package.json", "package-lock.json"])
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, "tailwind", file), Path.Combine(_app, file));
        }
    }

    public void Dispose() => Directory.Delete(_app, recursive: true);

    [Fact]
    public async Task Makes_CSS_for_the_classes_that_the_app_uses()
    {
        Write("Pages/Index.css", """
            @import 'tailwindcss';
            @plugin './plugin.js';
            @source '../Texts/*.txt';
            @theme { --color-brand: #0a6cff; }
            .button { @apply rounded px-4; }
            """);
        Write("Pages/plugin.js", "import plugin from 'tailwindcss/plugin'\nexport default plugin(({ addUtilities }) => addUtilities({ '.from-plugin': { color: 'red' } }))");
        Write("Pages/Button.tsx", "export const Button = () => <button className=\"button from-plugin\" />");
        Write("Texts/classes.txt", "pt-7");
        Write("Texts/classes.md", "pt-9");

        var (css, _) = await BuildAsync("""
            import './Index.css'
            import { Button } from './Button.tsx'
            export default ({ isOpen }) => <main className={`md:grid ${isOpen ? 'bg-brand/50' : "content-['no_way']"}`}><Button /></main>
            """);

        Assert.Contains(".button{border-radius:", css);
        Assert.Contains(".from-plugin{color:red}", css);
        Assert.Contains(".pt-7{", css);
        Assert.Contains(@".md\:grid{", css);
        Assert.Contains(@".bg-brand\/50{", css);
        Assert.Contains("no way", css);
        Assert.DoesNotContain(".pt-9{", css);
        Assert.DoesNotContain(".hidden{", css);
    }

    [Fact]
    public async Task A_CSS_module_can_use_Tailwind()
    {
        Write("Pages/app.css", "@import 'tailwindcss';\n@theme { --color-brand: #0a6cff; }");
        Write("Pages/Index.module.css", "@reference './app.css';\n.row { @apply text-brand; }");

        var (css, build) = await BuildAsync("import './app.css'\nimport { row } from './Index.module.css'\nexport default () => <p className={row} />");

        Assert.Contains(".Pages_Index_module_row{color:", css);
        Assert.Contains("\"Pages_Index_module_row\"", build.Server[^1].Source);
    }

    [Fact]
    public async Task Files_that_are_imported_are_read_together()
    {
        Write("Pages/app.css", "@import './tailwind.css';\n@import '../Styles/button.css';");
        Write("Pages/tailwind.css", "@import 'tailwindcss';");
        Write("Styles/button.css", ".button { @apply mt-1; background: url(images/logo.svg) }");
        Write("Styles/images/logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" />");

        var (css, build) = await BuildAsync("import './app.css'\nexport default () => <p />");

        Assert.Contains(".button{margin-top:", css);
        // The address starts from the folder of the file that has it.
        Assert.Contains($"/pageside/{Assert.Single(build.Files.Keys, f => f.StartsWith("logo-"))}", css);
    }

    [Fact]
    public async Task Has_what_is_new_when_a_file_is_saved()
    {
        Write("Styles/app.css", "@import 'tailwindcss';\n@import './colors.css';");
        Write("Styles/colors.css", "@theme { --color-brand: red; }");
        Write("Pages/Index.tsx", "import '../Styles/app.css'\nexport default () => <p className=\"pt-3\" />");
        var builder = new ClientBuilder(_app, isDevelopment: true);

        var css = await BuildAsync(builder);
        Assert.Contains(".pt-3 {", css);
        Assert.DoesNotContain(".pt-5 {", css);
        Assert.Contains(Path.Combine(Files.WithoutLinks(_app), "Styles"), builder.Folders);

        Write("Pages/Index.tsx", "import '../Styles/app.css'\nexport default () => <p className=\"pt-5 text-brand\" />");
        css = await BuildAsync(builder);
        Assert.Contains(".pt-5 {", css);
        Assert.Contains("--color-brand: red", css);

        Write("Styles/colors.css", "@theme { --color-brand: blue; }");
        Assert.Contains("--color-brand: blue", await BuildAsync(builder));

        // What is wrong in a file that no page imports any longer doesn't matter.
        Write("Styles/app.css", "@import './missing.css';\n@import 'tailwindcss';");
        await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync(builder));
        Write("Pages/Index.css", "p { color: red }");
        Write("Pages/Index.tsx", "import './Index.css'\nexport default () => <p />");
        Assert.Contains("color: red", await BuildAsync(builder));
    }

    [Theory]
    [InlineData("@import 'tailwindcss';\n.card { @apply missing; }", "Pages/Index.css(2,16): error : Cannot apply unknown utility class `missing`")]
    [InlineData("@import 'tailwindcss';\n.card { color: red;", "Pages/Index.css(2,1): error : Missing closing } at .card")]
    [InlineData("@import 'tailwindcss';\n@import './missing.css';", "Pages/Index.css(2,10): error : './missing.css' can't be found.")]
    [InlineData("@import 'tailwindcss';\n@config './missing.js';", "Pages/Index.css(2,10): error : './missing.js' can't be found.")]
    [InlineData("@import 'tailwindcss';\n@plugin 'missing';", "Pages/Index.css(2,10): error : 'missing' can't be found. Is the package installed?")]
    [InlineData("@import 'tailwindcss';\n@plugin './broken.js';", "Pages/broken.js(1,1): error : ")]
    [InlineData("@import 'tailwindcss';\n@import './part.css';", "Pages/part.css(3,10): error : Cannot apply unknown utility class `missing`")]
    public async Task Says_where_an_error_is(string css, string error)
    {
        Write("Pages/Index.css", css);
        Write("Pages/part.css", "\n.part {\n  @apply missing;\n}");
        Write("Pages/broken.js", ")");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync("import './Index.css'\nexport default () => <p />"));

        Assert.StartsWith(error, e.ForMSBuild);
    }

    [Fact]
    public async Task Says_that_an_older_version_does_not_work()
    {
        Write("Pages/Index.tsx", "export default () => <p />");
        var builder = new ClientBuilder(_app, isDevelopment: false);
        await builder.BuildAsync();
        Write("node_modules/tailwindcss/package.json", """{ "name": "tailwindcss", "version": "3.4.17" }""");
        Write("Pages/Index.css", "@tailwind utilities;");
        Write("Pages/Index.tsx", "import './Index.css'\nexport default () => <p />");

        var e = await Assert.ThrowsAsync<ClientBuildException>(builder.BuildAsync);

        Assert.Contains("The app has Tailwind 3.4.17, and it has to be version 4 or later.", e.Message);
    }

    /// <summary>What Tailwind's own search finds has to be found here too.</summary>
    [Theory]
    [InlineData("className=\"flex mt-2\"", "flex mt-2")]
    [InlineData("`p-1.5 ${on ? 'ml-2' : \"-mr-2\"}`", "p-1.5 ml-2 -mr-2")]
    [InlineData("clsx({ underline: on, 'hover:flex': on }, ['m-0.5'])", "underline hover:flex m-0.5")]
    [InlineData("\"w-[calc(100%-1rem)] bg-[url('/a.png')]\"", "w-[calc(100%-1rem)] bg-[url('/a.png')]")]
    [InlineData("\"before:content-['hi_there'] [&>svg]:w-4 w-(--width)\"", "before:content-['hi_there'] [&>svg]:w-4 w-(--width)")]
    [InlineData("'data-[state=open]:p-4 group-has-[a]:underline'", "data-[state=open]:p-4 group-has-[a]:underline")]
    [InlineData("\"!font-bold mt-2! bg-red-500/50 *:p-4 @md:flex\"", "!font-bold mt-2! bg-red-500/50 *:p-4 @md:flex")]
    [InlineData("<b class='flex'>grid</b>", "flex grid")]
    public void Finds_classes_in_code(string code, string classes)
    {
        var names = new HashSet<string>();

        ClassNames.AddTo(names, code);

        Assert.Superset(classes.Split(' ').ToHashSet(), names);
    }

    [Fact]
    public void Does_not_take_methods_for_classes()
    {
        var names = new HashSet<string>();

        ClassNames.AddTo(names, "orders.filter(o => o.total)");

        Assert.DoesNotContain("filter", names);
    }

    private async Task<(string Css, ClientBuild Build)> BuildAsync(string page)
    {
        Write("Pages/Index.tsx", page);
        var build = await new ClientBuilder(_app, isDevelopment: false).BuildAsync();
        return (CssOf(build), build);
    }

    private static async Task<string> BuildAsync(ClientBuilder builder) => CssOf(await builder.BuildAsync());

    private static string CssOf(ClientBuild build) => Encoding.UTF8.GetString(build.Files[Assert.Single(build.Pages["Index"].Styles)]);

    private void Write(string file, string content)
    {
        var path = Path.Combine(_app, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
