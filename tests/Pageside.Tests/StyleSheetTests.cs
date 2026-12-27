using System.Text;
using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Builds small apps with Sass and Tailwind.</summary>
public sealed class StyleSheetTests : IDisposable
{
    private readonly string _app = Directory.CreateTempSubdirectory("pageside-").FullName;

    public StyleSheetTests()
    {
        Write("package.json", """
            {
              "dependencies": { "react": "19.3.1", "react-dom": "19.3.1" },
              "devDependencies": { "sass": "1.109.0", "tailwindcss": "4.3.5" }
            }
            """);
    }

    public void Dispose() => Directory.Delete(_app, recursive: true);

    [Fact]
    public async Task Sass_is_built_with_the_parts_that_it_uses()
    {
        Write("Styles/_colors.scss", "$brand: #0a6cff; .logo { background: url(images/logo.svg) }");
        Write("Styles/images/logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" />");
        Write("Pages/Index.scss", "@use '../Styles/colors'; .card { .title { color: colors.$brand } }");

        var (css, build) = await BuildAsync("import './Index.scss'\nexport default () => <p />");

        Assert.Contains(".card .title{color:#0a6cff}", css);
        // The address starts from the folder of the part.
        Assert.Contains($"url(\"/pageside/{Assert.Single(build.Files.Keys, f => f.StartsWith("logo-"))}\")", css);
    }

    [Fact]
    public async Task A_class_in_a_Sass_module_has_the_same_name_on_the_server()
    {
        Write("Pages/Index.module.scss", ".list { .row { color: red } }");

        var (css, build) = await BuildAsync("import styles from './Index.module.scss'\nexport default () => <p className={styles.row} />");

        Assert.Contains(".Pages_Index_module_list .Pages_Index_module_row{color:red}", css);
        Assert.Contains("\"Pages_Index_module_row\"", build.Server);
    }

    [Fact]
    public async Task Tailwind_makes_CSS_for_the_classes_that_the_app_uses()
    {
        Write("Pages/Index.css", """
            @import 'tailwindcss';
            @plugin './plugin.js';
            @source '../Shared/*.txt';
            @theme { --color-brand: #0a6cff; }
            .button { @apply rounded px-4; }
            """);
        Write("Pages/plugin.js", "import plugin from 'tailwindcss/plugin'\nexport default plugin(({ addUtilities }) => addUtilities({ '.from-plugin': { color: 'red' } }))");
        Write("Pages/Button.tsx", "export const Button = () => <button className=\"button from-plugin\" />");
        Write("Shared/classes.txt", "pt-7");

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
        Assert.DoesNotContain(".hidden{", css);
    }

    [Theory]
    [InlineData("Pages/Index.scss", ".card {\n  color: $missing;\n}", "Pages/Index.scss(2,10): error : Undefined variable.")]
    [InlineData("Pages/Index.scss", "@use './missing';", "Pages/Index.scss(1,1): error : Can't find stylesheet to import.")]
    [InlineData("Pages/Index.css", "@import 'tailwindcss';\n.card { @apply missing; }", "Pages/Index.css(2,16): error : Cannot apply unknown utility class `missing`")]
    public async Task Says_where_an_error_is(string file, string content, string error)
    {
        Write(file, content);

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync($"import './{Path.GetFileName(file)}'\nexport default () => <p />"));

        Assert.StartsWith(error, e.ForMSBuild);
    }

    [Fact]
    public async Task Says_which_package_is_missing()
    {
        Write("package.json", """{ "dependencies": { "react": "19.3.1", "react-dom": "19.3.1" } }""");
        Write("Pages/Index.scss", ".card { color: red }");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync("import './Index.scss'\nexport default () => <p />"));

        Assert.Contains("The package 'sass' is missing. Write it under devDependencies in package.json.", e.Message);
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
        using var builder = new ClientBuilder(_app, isDevelopment: false);
        var build = await builder.BuildAsync();
        return (Encoding.UTF8.GetString(build.Files[Assert.Single(build.Pages["Index"].Styles)]), build);
    }

    private void Write(string file, string content)
    {
        var path = Path.Combine(_app, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
