using System.Text;

namespace Pageside.Tests;

public class SourceMapTests
{
    // Line 1 of the built file is from line 1, column 1 of a.ts. Line 2 is from line 3 of b.ts, and from column 5 of it after the
    // first ten characters. Line 3 comes from nowhere.
    private static readonly byte[] s_map = Encoding.UTF8.GetBytes("""{ "sources": ["../Pages/a.ts", "../Pages/b.ts"], "mappings": "AAAA;ACEA,UAAI;A" }""");

    [Theory]
    [InlineData("server.js:1:1", "Pages/a.ts:1:1")]
    [InlineData("server.js:1:40", "Pages/a.ts:1:1")]
    [InlineData("server.js:2:10", "Pages/b.ts:3:1")]
    [InlineData("server.js:2:11", "Pages/b.ts:3:5")]
    [InlineData("server.js:3:1", "server.js:3:1")]
    [InlineData("server.js:9:1", "server.js:9:1")]
    [InlineData("other.js:1:1", "other.js:1:1")]
    public void Finds_the_place_in_the_source(string place, string expected)
    {
        var stack = SourceMap.Translate($"Error: No\n    at Index ({place})", "server.js", s_map, Path.GetTempPath());

        Assert.Equal($"Error: No\n    at Index ({expected})", stack);
    }
}
