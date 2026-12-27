using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>Something that is known to be wrong in one of the packages that the app has.</summary>
/// <param name="Package">Name of the package.</param>
/// <param name="Version">The version that the app has.</param>
/// <param name="Severity">How bad it is: low, moderate, high or critical.</param>
/// <param name="Title">What it is.</param>
/// <param name="Versions">Which versions it is in, such as &lt;1.2.6.</param>
/// <param name="Url">Where there is more to read.</param>
internal sealed record Vulnerability(string Package, string Version, string Severity, string Title, string Versions, string Url)
{
    public override string ToString() => $"{Package} {Version} has a known vulnerability ({Severity}): {Title}. It is in the versions {Versions}. {Url}";

    /// <summary>The same as MSBuild wants it. The code makes it possible to turn it off, or to make it an error.</summary>
    public string ForMSBuild => $"package-lock.json : warning PAGESIDE001: {this}";
}

/// <param name="Vulnerabilities">What was found, with the worst first.</param>
/// <param name="Errors">Why some of the packages could not be looked up.</param>
internal sealed record AuditResult(IReadOnlyList<Vulnerability> Vulnerabilities, IReadOnlyList<string> Errors);

/// <summary>Asks the registries whether there are known vulnerabilities in the packages in package-lock.json, as npm audit does.</summary>
internal static partial class Audit
{
    private static readonly string[] s_severities = ["critical", "high", "moderate", "low"];

    /// <param name="folder">The folder with package-lock.json.</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    public static async Task<AuditResult> RunAsync(string folder, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(folder, "package-lock.json");
        var packages = File.Exists(path) ? JsonNode.Parse(await File.ReadAllTextAsync(path, cancellationToken))?["packages"] as JsonObject ?? [] : [];
        var installed = packages.Where(p => p.Key != "" && p.Value!["version"] is not null)
            .Select(p => (Name: (string?)p.Value!["name"] ?? PackageInstaller.NameOf(p.Key), Version: (string)p.Value!["version"]!)).ToHashSet();

        var registry = new Registry(folder);
        var found = new List<Vulnerability>();
        var errors = new List<string>();
        // A registry is only asked about its own packages, since the names of an organization's packages can be secret.
        foreach (var group in installed.GroupBy(p => registry.AddressOf(p.Name)))
        {
            var versions = group.ToLookup(p => p.Name, p => p.Version);
            try
            {
                var answer = await registry.GetAdvisoriesAsync(group.Key, versions, cancellationToken);
                found.AddRange(answer.SelectMany(p => p.Value!.AsArray().SelectMany(advisory => versions[p.Key]
                    .Where(version => IsIn((string?)advisory!["vulnerable_versions"] ?? "*", version))
                    .Select(version => new Vulnerability(
                        p.Key, version, Text(advisory!["severity"]), Text(advisory["title"]).TrimEnd('.'), Text(advisory["vulnerable_versions"]), Text(advisory["url"]))))));
            }
            catch (ClientBuildException e)
            {
                errors.Add(e.Message);
            }
            catch (InvalidOperationException)
            {
                errors.Add($"{group.Key} answered something else than vulnerabilities when it was asked about them.");
            }
        }

        return new([.. found.OrderBy(v => Array.IndexOf(s_severities, v.Severity) is var i and >= 0 ? i : s_severities.Length).ThenBy(v => v.Package, StringComparer.Ordinal)], errors);
    }

    /// <summary>The registry has been told all versions of a package, and can answer with what is in only one of them.</summary>
    private static bool IsIn(string range, string version) =>
        !VersionRange.TryParse(range, out var versions) || !PackageVersion.TryParse(version, out var parsed) || versions.Accepts(parsed, withPrereleases: true);

    /// <summary>MSBuild reads one line at a time.</summary>
    private static string Text(JsonNode? node) => Space().Replace((string?)node ?? "", " ").Trim();

    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex Space();
}
