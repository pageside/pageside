using System.Text.Json.Nodes;

namespace Pageside.Build;

/// <summary>Finds what CSS imports, beside it or in npm packages, such as tailwindcss/theme.</summary>
internal static class PackageStyles
{
    /// <param name="id">What is after @import.</param>
    /// <param name="folder">The folder with the file that asks.</param>
    /// <returns>The path to the file, or nothing if there isn't one.</returns>
    public static string? Find(string id, string folder)
    {
        var beside = Path.GetFullPath(Path.Combine(folder, id));
        return ((string?[])[beside, id[0] is '.' or '/' ? null : InPackage(id, folder)]).OfType<string>().SelectMany(p => (string[])[p, $"{p}.css"]).FirstOrDefault(File.Exists);
    }

    private static string? InPackage(string id, string folder)
    {
        var parts = id.Split('/', id[0] == '@' ? 3 : 2);
        var (name, rest) = id[0] == '@' ? (string.Join('/', parts.Take(2)), parts.ElementAtOrDefault(2)) : (parts[0], parts.ElementAtOrDefault(1));
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
        {
            var package = Path.Combine(at, "node_modules", name);
            var about = Path.Combine(package, "package.json");
            if (File.Exists(about))
            {
                var json = JsonNode.Parse(File.ReadAllText(about))!.AsObject();
                return Path.GetFullPath(Path.Combine(package, Exported(json["exports"], rest is null ? "." : $"./{rest}") ?? rest ?? (string?)json["style"] ?? "index.css"));
            }
        }

        return null;
    }

    private static string? Exported(JsonNode? exports, string path)
    {
        if (exports is not JsonObject paths || !paths.Any(p => p.Key.StartsWith('.')))
        {
            return path == "." ? Choose(exports) : null;
        }

        if (paths[path] is { } exact)
        {
            return Choose(exact);
        }

        foreach (var (pattern, target) in paths.Where(p => p.Key.Contains('*')).OrderByDescending(p => p.Key.Length))
        {
            var parts = pattern.Split('*');
            if (path.Length >= pattern.Length - 1 && path.StartsWith(parts[0], StringComparison.Ordinal) && path.EndsWith(parts[1], StringComparison.Ordinal))
            {
                return Choose(target)?.Replace("*", path[parts[0].Length..^parts[1].Length]);
            }
        }

        return null;
    }

    /// <summary>The same name can be one file for those who ask for CSS, and another for JavaScript.</summary>
    private static string? Choose(JsonNode? target) => target switch
    {
        JsonValue file => (string?)file,
        JsonArray files => files.Select(Choose).FirstOrDefault(f => f is not null),
        JsonObject choices => choices.Where(c => c.Key is "style" or "default").Select(c => Choose(c.Value)).FirstOrDefault(f => f is not null),
        _ => null,
    };
}
