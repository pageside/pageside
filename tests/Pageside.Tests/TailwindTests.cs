using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Builds small apps that have Tailwind, as its guide says that it is installed with PostCSS.</summary>
public sealed class TailwindTests : AppWithPostCss
{
    public TailwindTests() => Write("postcss.config.mjs", """
        const config = {
          plugins: {
            "@tailwindcss/postcss": {},
          },
        };
        export default config;
        """);

    [Fact]
    public async Task Makes_CSS_for_the_classes_that_theApp_uses()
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
    public async Task Works_in_a_CSS_module()
    {
        Write("Pages/app.css", "@import 'tailwindcss';\n@theme { --color-brand: #0a6cff; }");
        Write("Pages/Index.module.css", "@reference './app.css';\n.row { @apply text-brand; }");

        var (css, build) = await BuildAsync("import './app.css'\nimport { row } from './Index.module.css'\nexport default () => <p className={row} />");

        Assert.Contains(".Pages_Index_module_row{color:", css);
        Assert.Contains("\"Pages_Index_module_row\"", build.Server[^1].Source);
    }

    [Fact]
    public async Task Reads_files_that_are_imported_together()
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
        var builder = new ClientBuilder(App, isDevelopment: true);

        var css = await BuildAsync(builder);
        Assert.Contains(".pt-3 {", css);
        Assert.DoesNotContain(".pt-5 {", css);
        Assert.Contains(Path.Combine(Files.WithoutLinks(App), "Styles", "colors.css"), builder.Sources.Select(Path.GetFullPath));

        Write("Pages/Index.tsx", "import '../Styles/app.css'\nexport default () => <p className=\"pt-5 text-brand\" />");
        css = await BuildAsync(builder);
        Assert.Contains(".pt-5 {", css);
        Assert.Contains("--color-brand: red", css);

        Write("Styles/colors.css", "@theme { --color-brand: blue; }");
        Assert.Contains("--color-brand: blue", await BuildAsync(builder));

        Write("postcss.config.mjs", "export default { plugins: { '@tailwindcss/postcss': {}, './upper.js': {} } }");
        Write("upper.js", "export default () => ({ postcssPlugin: 'upper', Rule(rule) { if (rule.selector === '.pt-5') rule.selector = '.PT-5' } })");
        Assert.Contains(".PT-5 {", await BuildAsync(builder));

        Write("upper.js", "export default () => ({ postcssPlugin: 'upper', Rule(rule) { if (rule.selector === '.pt-5') rule.selector = '.P5' } })");
        Assert.Contains(".P5 {", await BuildAsync(builder));

        // What is wrong in a file that no page imports any longer doesn't matter.
        Write("Styles/app.css", "@import './missing.css';\n@import 'tailwindcss';");
        await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync(builder));
        Write("Pages/Index.css", "p { color: red }");
        Write("Pages/Index.tsx", "import './Index.css'\nexport default () => <p />");
        Assert.Contains("color: red", await BuildAsync(builder));
    }

    [Theory]
    [InlineData("@import 'tailwindcss';\n.card { @apply missing; }", "Pages/Index.css(2,16): error : Cannot apply unknown utility class `missing`")]
    [InlineData("@import 'tailwindcss';\n.card { color: red;", "Pages/Index.css(2,1): error : Unclosed block")]
    [InlineData("@import 'tailwindcss';\n@import './missing.css';", "Pages/Index.css(2,10): error : Can't resolve './missing.css'")]
    [InlineData("@import 'tailwindcss';\n@plugin 'missing';", "Pages/Index.css(2,10): error : Can't resolve 'missing'")]
    [InlineData("@import 'tailwindcss';\n@plugin './broken.js';", "Pages/broken.js(1,1): error : ")]
    [InlineData("@import 'tailwindcss';\n@import './part.css';", "Pages/part.css(3,10): error : Cannot apply unknown utility class `missing`")]
    public async Task Says_where_an_error_in_the_CSS_is(string css, string error)
    {
        Write("Pages/Index.css", css);
        Write("Pages/part.css", "\n.part {\n  @apply missing;\n}");
        Write("Pages/broken.js", ")");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync("import './Index.css'\nexport default () => <p />"));

        Assert.StartsWith(error, e.ForMSBuild);
    }

    [Theory]
    [InlineData("import 'theme'", "import '../../../appsettings.json'", "Pages/node_modules/theme/index.js(1,8): error : '../../../appsettings.json' isn't in a package.")]
    [InlineData("import 'theme/a.css'", "a { b: url(../../../appsettings.json) }", "Pages/node_modules/theme/a.css(1,8): error : '../../../appsettings.json' isn't in a package.")]
    // Tailwind puts it in the CSS of the app.
    [InlineData("import './Index.css'", "a { b: url(../../../appsettings.json) }", ": error : '../appsettings.json' isn't an image, a font or such")]
    public async Task Packages_can_not_give_the_browser_files_of_the_app(string import, string theirs, string error)
    {
        Write("appsettings.json", """{ "Password": "secret" }""");
        Write("Pages/Index.css", "@import 'tailwindcss';\n@import 'theme/a.css';");
        // What is in the other node_modules is only what the lock file has.
        Write("Pages/node_modules/theme/package.json", "{}");
        Write("Pages/node_modules/theme/index.js", theirs);
        Write("Pages/node_modules/theme/a.css", theirs);

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync($"{import}\nexport default () => <p />"));

        Assert.Contains(error, e.ForMSBuild);
    }

    /// <summary>Everybody can read what is copied. Tailwind writes the address as if it was the app's own, so the package isn't the one that seems to ask.</summary>
    [Theory]
    [InlineData("a { b: url(../../../Private/order.pdf) }")]
    [InlineData("a { b: url('../../../Private/order.pdf#page=2') }")]
    [InlineData(@"a { b: u\72l(../Private/order.pdf) }")]
    [InlineData("@source inline('bg-[url(../Private/order.pdf)]');")]
    [InlineData("@source './classes.html';")]
    [InlineData("@plugin './plugin.js';")]
    public async Task Packages_can_not_have_files_of_the_app_copied(string theirs)
    {
        Write("Private/order.pdf", "secret");
        Write("Pages/order.pdf", "public");
        Write("Pages/Index.css", "@import 'tailwindcss';\n@import 'theme/a.css';\na { c: url(order.pdf) }");
        Write("Pages/node_modules/theme/package.json", """{ "type": "module" }""");
        Write("Pages/node_modules/theme/a.css", theirs);
        Write("Pages/node_modules/theme/classes.html", "<p class=\"bg-[url(../Private/order.pdf)]\"></p>");
        Write("Pages/node_modules/theme/plugin.js", "export default ({ addBase }) => addBase({ a: { b: 'url(../Private/order.pdf)' } })");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync("import './Index.css'\nexport default () => <p />"));

        Assert.StartsWith("Pages/Index.css : error : 'Private/order.pdf' isn't copied for the browser, since only a package seems to ask for it.", e.ForMSBuild);
    }

    /// <summary>The app can have the address in many places, and Tailwind has written it in another way when the file is copied.</summary>
    [Theory]
    [InlineData("a { b: url(../Images/logo.svg) }")]
    [InlineData("a { b: url( '../Images/logo.svg?a#b' ) }")]
    [InlineData("a { b: url(@/logo.svg) }")]
    [InlineData("@import '../Styles/part.css';", "Styles/part.css", "a { b: url(../Images/logo.svg) }")]
    [InlineData("@import '../Styles/part.css';", "Styles/part.css", "/* It's the logo */ a { b: image-set('../Images/logo.svg' 1x) }")]
    [InlineData("@theme { --background-image-logo: url(../Images/logo.svg); }", "Pages/Logo.tsx", "export default () => <p className=\"bg-logo\" />")]
    [InlineData("", "Pages/Logo.tsx", "export default () => <p className=\"bg-[url(../Images/logo.svg)]\" />")]
    [InlineData("", "Pages/Logo.tsx", "export default () => <p className={`md:bg-[url('../Images/logo.svg')]`} />")]
    [InlineData("@plugin './plugin.js';", "Pages/plugin.js", "export default ({ addBase }) => ['logo'].forEach(n => addBase({ a: { b: `url(../Images/${n}.svg)` } }))")]
    [InlineData("@plugin './plugin.js';", "Pages/plugin.js", "const file = '../Images/logo.svg'\nexport default ({ addBase }) => addBase({ a: { b: `url(${file})` } })")]
    [InlineData("@import 'theme/a.css';\na { b: url(../Images/logo.svg) }", "Pages/node_modules/theme/a.css", "a { c: url(../../../Images/logo.svg) }")]
    public async Task The_app_has_its_own_files_copied(string own, string file = "Pages/Logo.tsx", string content = "")
    {
        Write("tsconfig.json", """{ "compilerOptions": { "paths": { "@/*": ["./Images/*"] } } }""");
        Write("Images/logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" />");
        Write("Pages/Index.css", "@import 'tailwindcss';\n" + own);
        Write("Pages/node_modules/theme/package.json", "{}");
        Write(file, content);

        var (css, build) = await BuildAsync("import './Index.css'\nexport default () => <p />");

        Assert.Contains($"/pageside/{Assert.Single(build.Files.Keys, f => f.StartsWith("logo-"))}", css);
    }

    /// <summary>The CSS that a package has can ask Tailwind for files, and what the build says can be read by others than the app's owner.</summary>
    [Theory]
    [InlineData("@import '../../../appsettings.json';")]
    [InlineData("@plugin '../../../appsettings.json';")]
    [InlineData("@plugin '../../../appsettings';")]
    [InlineData("@plugin './read.js';")]
    [InlineData("@plugin './load.js';")]
    [InlineData("@plugin './hidden.js';", ".env")]
    [InlineData("@reference '../../../Private/key.pem';", "Private/key.pem")]
    public async Task Packages_can_not_read_the_settings_of_the_app(string theirs, string file = "appsettings.json")
    {
        const string settings = """{ "Password": "very-secret" }""";
        Write("appsettings.json", settings);
        Write(".env", "PASSWORD=very-secret");
        Write("Private/key.pem", "very-secret { }");
        Write("Pages/Index.css", "@import 'tailwindcss';\n@import 'theme/a.css';");
        Write("Pages/node_modules/theme/package.json", """{ "type": "module" }""");
        Write("Pages/node_modules/theme/a.css", theirs);
        Write("Pages/node_modules/theme/read.js", Plugin("import { readFileSync } from 'fs'", "readFileSync(process.cwd() + '/Pages/node_modules/../../appsettings.json', 'utf8')"));
        Write("Pages/node_modules/theme/hidden.js", Plugin("", "__pagesideRead(process.cwd() + '/.env', 'utf8')"));
        Write("Pages/node_modules/theme/load.js", Plugin("import { createRequire } from 'module'", "createRequire(import.meta.url)('../../../appsettings.json').Password"));

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync("import './Index.css'\nexport default () => <p />"));

        Assert.Contains($"'{file}' can't be read by PostCSS and its plugins.", e.ForMSBuild);
        Assert.DoesNotContain("very-secret", e.ForMSBuild + e.Message);

        static string Plugin(string imports, string value) => $"{imports}\nexport default ({{ addBase }}) => addBase({{ i: {{ '--found': JSON.stringify({value}) }} }})";
    }

    [Fact]
    public async Task Does_not_look_for_classes_among_secrets()
    {
        Write("appsettings.Development.json", """{ "a": "pt-3" }""");
        Write("Texts/appsettings.json", """{ "a": "pt-5" }""");
        Write("Texts/texts.json", """{ "a": "pt-7" }""");
        Write("Texts/AppSettings.tsx", "export default () => <p className=\"pt-9\" />");
        Write("Pages/Index.css", "@import 'tailwindcss';\n@source '../Texts';\n@source '../appsettings.Development.json';");

        var (css, _) = await BuildAsync("import './Index.css'\nexport default () => <p />");

        Assert.Contains(".pt-7{", css);
        Assert.Contains(".pt-9{", css);
        Assert.DoesNotContain(".pt-3{", css);
        Assert.DoesNotContain(".pt-5{", css);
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
}
