using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>A version of an npm package, such as 1.2.3 or 2.0.0-rc.1.</summary>
internal sealed partial record PackageVersion(long Major, long Minor, long Patch, string Prerelease = "") : IComparable<PackageVersion>
{
    public static bool TryParse(string text, [NotNullWhen(true)] out PackageVersion? version)
    {
        var match = Pattern().Match(text.Trim());
        version = match.Success
            ? new(long.Parse(match.Groups[1].Value), long.Parse(match.Groups[2].Value), long.Parse(match.Groups[3].Value), match.Groups[4].Value)
            : null;
        return match.Success;
    }

    public int CompareTo(PackageVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var numbers = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (numbers != 0 || Prerelease == other.Prerelease)
        {
            return numbers;
        }

        // 1.0.0-rc.1 comes before 1.0.0.
        return Prerelease == "" ? 1 : other.Prerelease == "" ? -1 : ComparePrereleases(Prerelease.Split('.'), other.Prerelease.Split('.'));
    }

    private static int ComparePrereleases(string[] left, string[] right)
    {
        foreach (var (a, b) in left.Zip(right))
        {
            var order = (long.TryParse(a, out var x), long.TryParse(b, out var y)) switch
            {
                (true, true) => x.CompareTo(y),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(a, b),
            };
            if (order != 0)
            {
                return order;
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}{(Prerelease == "" ? "" : $"-{Prerelease}")}";

    [GeneratedRegex(@"^[v=]*(\d{1,15})\.(\d{1,15})\.(\d{1,15})(?:-([\w.-]+))?(?:\+[\w.-]+)?$", RegexOptions.ECMAScript)]
    private static partial Regex Pattern();
}

/// <summary>Which versions a package.json accepts, such as ^1.2.0 or &gt;=1 &lt;3 || 4.x. The rules are those of npm.</summary>
internal sealed partial class VersionRange
{
    /// <summary>A version has to pass all of the comparisons in one of the lists.</summary>
    private readonly List<List<(string Operator, PackageVersion Version)>> _alternatives = [];

    public static bool TryParse(string text, [NotNullWhen(true)] out VersionRange? range)
    {
        range = new();
        foreach (var alternative in text.Split("||"))
        {
            // 1.2 - 2 is another way to write >=1.2 <=2, and >= 1.2 is the same as >=1.2.
            var part = SpaceAfterOperator().Replace(Hyphen().Replace(alternative, ">=$1 <=$2"), "$1");
            var comparisons = new List<(string, PackageVersion)>();
            foreach (var comparator in part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Comparator().Match(comparator) is not { Success: true } match)
                {
                    range = null;
                    return false;
                }

                comparisons.AddRange(Comparisons(match));
            }

            range._alternatives.Add(comparisons);
        }

        return true;
    }

    /// <param name="version">The version.</param>
    /// <param name="withPrereleases">Whether 1.0.0-rc.1 is in &lt;1.0.0, which it isn't when packages are chosen.</param>
    public bool Accepts(PackageVersion version, bool withPrereleases = false) => _alternatives.Exists(comparisons =>
        comparisons.TrueForAll(c => c.Operator switch
        {
            ">=" => version.CompareTo(c.Version) >= 0,
            ">" => version.CompareTo(c.Version) > 0,
            "<" => version.CompareTo(c.Version) < 0,
            _ => version.CompareTo(c.Version) <= 0,
        })
        // A prerelease has to be asked for: ^1.0.0-rc.1 accepts 1.0.0-rc.2 but not 1.1.0-rc.1.
        && (withPrereleases || version.Prerelease == ""
            || comparisons.Exists(c => c.Version.Prerelease != "" && c.Version with { Prerelease = "" } == version with { Prerelease = "" })));

    private static IEnumerable<(string, PackageVersion)> Comparisons(Match match)
    {
        // 1, 1.2, 1.x and * leave numbers out.
        var numbers = Enumerable.Range(2, 3).Select(i => match.Groups[i].Value).TakeWhile(n => n is not ("" or "x" or "X" or "*")).Select(long.Parse).ToArray();
        long Number(int i) => numbers.ElementAtOrDefault(i);
        var isWhole = numbers.Length == 3;
        var version = new PackageVersion(Number(0), Number(1), Number(2), isWhole ? match.Groups[5].Value : "");
        PackageVersion Next(int i) => i switch
        {
            0 => new(Number(0) + 1, 0, 0),
            1 => new(Number(0), Number(1) + 1, 0),
            _ => new(Number(0), Number(1), Number(2) + 1),
        };

        var name = match.Groups[1].Value;
        if (numbers.Length == 0)
        {
            return name is "<" or ">" ? [("<", version)] : [(">=", version)];
        }

        var last = numbers.Length - 1;
        return name switch
        {
            ">=" or "<" => [(name, version)],
            ">" => [isWhole ? (">", version) : (">=", Next(last))],
            "<=" => [isWhole ? ("<=", version) : ("<", Next(last))],
            // The first number that isn't zero stays the same.
            "^" => [(">=", version), ("<", Next(Array.FindIndex(numbers, n => n > 0) is var first and >= 0 ? first : last))],
            "~" or "~>" => [(">=", version), ("<", Next(Math.Min(last, 1)))],
            _ => isWhole ? [(">=", version), ("<=", version)] : [(">=", version), ("<", Next(last))],
        };
    }

    [GeneratedRegex(@"^\s*(\S+)\s+-\s+(\S+)\s*$")]
    private static partial Regex Hyphen();

    [GeneratedRegex(@"([<>=~^])\s+")]
    private static partial Regex SpaceAfterOperator();

    [GeneratedRegex(@"^(>=|<=|~>|[<>=~^]?)[v=]*(\d{1,15}|[xX*])(?:\.(\d{1,15}|[xX*]))?(?:\.(\d{1,15}|[xX*]))?(?:-([\w.-]+))?(?:\+[\w.-]+)?$", RegexOptions.ECMAScript)]
    private static partial Regex Comparator();
}
