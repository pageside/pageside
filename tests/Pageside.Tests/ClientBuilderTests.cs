using System.Text;
using System.Text.RegularExpressions;
using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Builds small apps with the npm packages of the sample app in React.</summary>
public sealed partial class ClientBuilderTests : IDisposable
{
    private readonly string _app = Directory.CreateTempSubdirectory("pageside-").FullName;

    public ClientBuilderTests()
    {
        foreach (var file in (string[])["package.json", "package-lock.json"])
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, "react", file), Path.Combine(_app, file));
        }
    }

    public void Dispose() => Directory.Delete(_app, recursive: true);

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
            Assert.All(classes, name => Assert.Contains($"\"{name}\"", build.Server));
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
        Assert.Contains($"\"/pageside/{file}\"", build.Server);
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

        Assert.Contains("\"from a folder\"", build.Server);
        Assert.Contains("\"Pages_parts_part_part\"", build.Server);
        Assert.Contains(".Pages_parts_part_part{", Text(build, build.Pages["Index"].Styles.Single()));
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
    public async Task Only_builds_pages_from_files_with_a_default_export()
    {
        Write("Pages/Index.tsx", "import { Button } from './Button.tsx'\nexport default () => <Button />");
        Write("Pages/Button.tsx", "export const Button = () => <button />");

        var build = await BuildAsync();

        Assert.Equal(["Index"], build.Pages.Keys);
    }

    [Fact]
    public async Task An_app_can_be_in_a_folder_that_a_link_leads_to()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only an administrator can make links on Windows.");
        Write("Pages/Index.module.css", ".list { color: red }");
        Write("Pages/Index.tsx", """
            import styles from './Index.module.css'
            export default () => <ul className={styles.list} />
            """);
        var link = $"{_app}-link";
        Directory.CreateSymbolicLink(link, Path.GetDirectoryName(_app)!);
        try
        {
            using var builder = new ClientBuilder(Path.Combine(link, Path.GetFileName(_app)), isDevelopment: true);

            var build = await builder.BuildAsync();

            Assert.Equal(["Index"], build.Pages.Keys);
            Assert.Equal([Path.Combine(Files.WithoutLinks(_app), "Pages")], builder.Folders);
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Theory]
    [InlineData("export default () => <p>\n  </h1>", "Pages/Index.tsx(2,5): error")]
    [InlineData("import './missing.ts'\nexport default () => <p />", "Pages/Index.tsx(1,8): error")]
    [InlineData("import 'missing'\nexport default () => <p />", "Pages/Index.tsx(1,8): error")]
    public async Task Says_where_an_error_is(string page, string place)
    {
        Write("Pages/Index.tsx", page);

        var e = await Assert.ThrowsAsync<ClientBuildException>(BuildAsync);

        Assert.StartsWith(place, e.ForMSBuild);
    }

    private async Task<ClientBuild> BuildAsync()
    {
        using var builder = new ClientBuilder(_app, isDevelopment: false);
        return await builder.BuildAsync();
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
