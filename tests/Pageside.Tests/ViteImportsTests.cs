using System.Text.RegularExpressions;
using Pageside.Build;

namespace Pageside.Tests;

public sealed class ViteImportsTests : IDisposable
{
    private readonly string _app = Directory.CreateTempSubdirectory("pageside-").FullName;

    public ViteImportsTests()
    {
        foreach (var file in (string[])["Pages/a.ts", "Pages/b.ts", "Pages/parts/c.ts", "Pages/parts/d.tsx", "Texts/e.md"])
        {
            Write(file, "");
        }
    }

    public void Dispose() => Directory.Delete(_app, recursive: true);

    [Theory]
    [InlineData("import.meta.glob('./*.ts')", "({ './b.ts': () => import('/Pages/b.ts') })")]
    [InlineData("import.meta.glob<Part>('./parts/*', { import: 'default' })", "({ './parts/c.ts': () => import('/Pages/parts/c.ts').then(m => m['default']), './parts/d.tsx': () => import('/Pages/parts/d.tsx').then(m => m['default']) })")]
    [InlineData("import.meta.glob(['./**/*.{ts,tsx}', '!**/b.ts', '!./parts/c.ts'])", "({ './parts/d.tsx': () => import('/Pages/parts/d.tsx') })")]
    [InlineData("import.meta.glob('../Texts/*.md', { query: '?raw' })", "({ '../Texts/e.md': () => import('/Texts/e.md?raw') })")]
    [InlineData("import.meta.glob('/Texts/*.md', { eager: true })", "({ '/Texts/e.md': $glob0$ })\nimport * as $glob0$ from '/Texts/e.md'")]
    [InlineData("import.meta.glob('./parts/c.ts', { eager: true, import: 'name' })", "({ './parts/c.ts': $glob0$ })\nimport { name as $glob0$ } from '/Pages/parts/c.ts'")]
    [InlineData("import.meta.glob(\n  './none/*',\n)", "({  })\n\n")]
    [InlineData("import.meta.glob(pattern)", "import.meta.glob(pattern)")]
    public void Replaces_a_pattern_with_the_files(string code, string expected)
    {
        var result = ViteImports.ExpandGlobs(code, Path.Combine(_app, "Pages", "a.ts"), _app, _ => { });

        Assert.Equal(expected, result.Replace(_app.Replace('\\', '/'), "").Replace('"', '\''));
    }

    [Fact]
    public void Tells_which_folders_can_get_new_files()
    {
        var folders = new List<string>();

        ViteImports.ExpandGlobs("import.meta.glob(['./parts/*.ts', '../Texts/**/*.md'])", Path.Combine(_app, "Pages", "a.ts"), _app, folders.Add);

        Assert.Equal(["Pages/parts", "Texts"], folders.Select(f => Path.GetRelativePath(_app, f).Replace('\\', '/')));
    }

    [Fact]
    public void Only_values_for_the_browser_are_taken_from_the_env_files()
    {
        Write(".env", "# Comment\nVITE_NAME=\"My shop\" # Name\nexport VITE_KEY=abc\nVITE_SAME=1\nSECRET=hidden\n");
        Write(".env.production", "VITE_SAME=2\n");
        Write(".env.development", "VITE_SAME=3\n");

        var flags = string.Join('\n', ViteImports.EnvironmentFlags(_app, isDevelopment: false, isServer: true));

        Assert.Contains("--define:import.meta.env.VITE_NAME=\"My shop\"", flags);
        Assert.Contains("--define:import.meta.env.VITE_KEY=\"abc\"", flags);
        Assert.Contains("--define:import.meta.env.VITE_SAME=\"2\"", flags);
        Assert.Contains("--define:import.meta.env.DEV=false", flags);
        Assert.Contains("--define:import.meta.env.SSR=true", flags);
        Assert.DoesNotContain("hidden", flags);
    }

    [Theory]
    [InlineData("*.ts", "a.ts", true)]
    [InlineData("*.ts", "a/b.ts", false)]
    [InlineData("**/*.ts", "a.ts", true)]
    [InlineData("**/*.ts", "a/b/c.ts", true)]
    [InlineData("a/**", "a/b/c.ts", true)]
    [InlineData("?.{js,ts}", "a.js", true)]
    [InlineData("?.{js,ts}", "ab.js", false)]
    [InlineData("[ab].ts", "b.ts", true)]
    [InlineData("[!ab].ts", "b.ts", false)]
    public void Follows_the_pattern(string pattern, string path, bool isMatch) => Assert.Equal(isMatch, Glob.ToRegex(pattern).IsMatch(path));

    [Theory]
    [InlineData("one", "dist/one.css")]
    [InlineData("one/theme.css", "dist/theme.css")]
    [InlineData("one/parts/a.css", "dist/parts/a.css")]
    [InlineData("@some/two", "two.css")]
    [InlineData("@some/two/scss/all", "scss/all")]
    [InlineData("three", null)]
    public void Finds_CSS_in_a_package(string id, string? expected)
    {
        Write("node_modules/one/package.json", """
            { "exports": { ".": { "import": "./index.js", "style": "./dist/one.css" }, "./theme.css": "./dist/theme.css", "./parts/*": { "default": "./dist/parts/*" } } }
            """);
        Write("node_modules/@some/two/package.json", """{ "main": "index.js", "style": "two.css" }""");

        var file = PackageFile.Find(id, Path.Combine(_app, "Pages"), "style");

        Assert.Equal(expected, file is null ? null : Regex.Replace(Path.GetRelativePath(Path.Combine(_app, "node_modules"), file).Replace('\\', '/'), "^(@some/)?[^/]+/", ""));
    }

    private void Write(string file, string content)
    {
        var path = Path.Combine(_app, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
