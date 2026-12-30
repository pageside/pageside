using System.Reflection;
using System.Text;

namespace Pageside.CSharp.Tests;

/// <summary>
/// Tests the JavaScript that the pages share, as it is in the packages. The tests that run translated code only have what each uses of it.
/// </summary>
public sealed class LibraryTests
{
    private static readonly Assembly s_headless = typeof(Headless).Assembly;

    [Fact]
    public void Is_minified()
    {
        Assembly[] packages = [typeof(View).Assembly, s_headless];
        var scripts = packages.SelectMany(p => p.GetManifestResourceNames().Select(name =>
        {
            using var stream = p.GetManifestResourceStream(name)!;
            return (Name: name, Text: new StreamReader(stream).ReadToEnd().Trim());
        })).ToList();

        Assert.Equal(["csjsx.js", "dotnet.parts", "form.js", "headless.parts", "http.parts"], scripts.Select(s => s.Name).Order());
        Assert.All(scripts, s => Assert.DoesNotContain("  ", s.Text));
    }

    [Fact]
    public void Has_what_any_of_the_pages_uses_and_nothing_else()
    {
        string first = "$.start(x => [...net.where(x, headless.menu)])", second = "$.start(x => $http.writeDecimal(x))";
        var app = new AppScripts([first, second]);

        var files = ClientFiles.Of("First", first, usesDotNet: true, usesHttp: false, [("headless", s_headless)], app);
        var others = ClientFiles.Of("Second", second, usesDotNet: false, usesHttp: true, [], app);

        Assert.Equal(["First", "csjsx", "dotnet", "headless"], files.Select(NameOf));
        Assert.Equal(["Second", "csjsx", "dotnet", "http"], others.Select(NameOf));
        // The browser gets each file once.
        Assert.Same(files[1], others[1]);
        Assert.Same(files[2], others[2]);
        Assert.Contains($"import * as net from './{files[2].File}'", TextOf(others[3]));

        // http.js needs decimalText.
        Assert.All(["where", "decimalText"], name => Assert.Contains(name, ExportsOf(files[2])));
        Assert.All(["select", "decimalAdd", "dateText"], name => Assert.DoesNotContain(name, ExportsOf(files[2])));
        Assert.Contains("menu", ExportsOf(files[3]));
        Assert.DoesNotContain("combobox", ExportsOf(files[3]));
        Assert.Equal(["writeDecimal"], ExportsOf(others[3]));
    }

    private static string NameOf(PageAsset file) => file.File.Split('-')[0];

    private static string TextOf(PageAsset file) => Encoding.UTF8.GetString(file.Content);

    private static IEnumerable<string> ExportsOf(PageAsset file) =>
        TextOf(file).Split('\n').Where(line => line.StartsWith("export ")).Select(line => line.Split([' ', '=', '(', '{'], 4)[line.Contains("async function") ? 3 : 2]);
}
