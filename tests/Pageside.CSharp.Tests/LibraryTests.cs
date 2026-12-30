using System.Reflection;

namespace Pageside.CSharp.Tests;

/// <summary>Tests the JavaScript that the pages share, as it is in the packages. The other tests use it.</summary>
public sealed class LibraryTests
{
    [Fact]
    public void Is_minified()
    {
        Assembly[] packages = [typeof(View).Assembly, typeof(Headless).Assembly];
        var scripts = packages.SelectMany(p => p.GetManifestResourceNames().Select(name =>
        {
            using var stream = p.GetManifestResourceStream(name)!;
            return (name, Text: new StreamReader(stream).ReadToEnd().Trim());
        })).ToList();

        Assert.Equal(["csjsx.js", "dotnet.js", "form.js", "headless.js", "http.js"], scripts.Select(s => s.name).Order());
        Assert.All(scripts, s => Assert.DoesNotContain("\n", s.Text));
    }
}
