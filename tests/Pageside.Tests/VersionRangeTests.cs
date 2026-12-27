using Pageside.Build;

namespace Pageside.Tests;

public class VersionRangeTests
{
    [Theory]
    [InlineData("1.2.3", "1.2.3", true)]
    [InlineData("1.2.3", "1.2.4", false)]
    [InlineData("^1.2.3", "1.9.0", true)]
    [InlineData("^1.2.3", "1.2.2", false)]
    [InlineData("^1.2.3", "2.0.0", false)]
    [InlineData("^0.2.3", "0.2.9", true)]
    [InlineData("^0.2.3", "0.3.0", false)]
    [InlineData("^0.0.3", "0.0.4", false)]
    [InlineData("^0.0", "0.0.9", true)]
    [InlineData("^0.0", "0.1.0", false)]
    [InlineData("~1.2.3", "1.2.9", true)]
    [InlineData("~1.2.3", "1.3.0", false)]
    [InlineData("~1", "1.9.0", true)]
    [InlineData("1.x", "1.4.0", true)]
    [InlineData("1.x", "2.0.0", false)]
    [InlineData("1.2", "1.2.7", true)]
    [InlineData("*", "7.0.0", true)]
    [InlineData("", "7.0.0", true)]
    [InlineData(">=1.2 <3", "2.9.9", true)]
    [InlineData(">= 1.2 < 3", "3.0.0", false)]
    [InlineData(">1.2", "1.2.5", false)]
    [InlineData(">1.2", "1.3.0", true)]
    [InlineData("<=1.2", "1.2.5", true)]
    [InlineData("1.2 - 2", "2.9.0", true)]
    [InlineData("1.2 - 2", "3.0.0", false)]
    [InlineData("^16 || ^17 || >=18", "17.0.2", true)]
    [InlineData("^16 || ^17", "18.0.0", false)]
    [InlineData("^1.0.0", "1.1.0-rc.1", false)]
    [InlineData("^1.0.0-rc.1", "1.0.0-rc.2", true)]
    [InlineData("^1.0.0-rc.1", "1.0.0-beta.9", false)]
    [InlineData("^1.0.0-rc.1", "1.1.0-rc.1", false)]
    [InlineData("^1.0.0-rc.1", "1.1.0", true)]
    public void Accepts_the_same_versions_as_npm(string text, string version, bool isAccepted)
    {
        Assert.True(VersionRange.TryParse(text, out var range));
        Assert.True(PackageVersion.TryParse(version, out var parsed));

        Assert.Equal(isAccepted, range.Accepts(parsed));
    }

    [Theory]
    [InlineData("<1.1.0", "1.1.0-rc.1", true)]
    [InlineData("<1.1.0", "1.1.0", false)]
    [InlineData(">=1.0.0 <1.1.0", "1.0.5-rc.1", true)]
    public void Has_prereleases_too_when_it_is_asked_to(string text, string version, bool isAccepted)
    {
        Assert.True(VersionRange.TryParse(text, out var range));
        Assert.True(PackageVersion.TryParse(version, out var parsed));

        Assert.Equal(isAccepted, range.Accepts(parsed, withPrereleases: true));
    }

    [Theory]
    [InlineData("next")]
    [InlineData("file:../other")]
    [InlineData("github:someone/something")]
    public void Knows_what_is_not_a_range(string text) => Assert.False(VersionRange.TryParse(text, out _));

    [Fact]
    public void Sorts_versions_as_npm()
    {
        string[] sorted = ["1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0", "1.2.0", "1.10.0"];

        var versions = sorted.Reverse().Select(v => PackageVersion.TryParse(v, out var version) ? version : null).Order().Select(v => v!.ToString());

        Assert.Equal(sorted, versions);
    }
}
