using System.Text.Json.Nodes;

namespace Pageside.Build;

/// <summary>Finds files with CSS in npm packages, such as tailwindcss/theme or bootstrap/scss/bootstrap.</summary>
internal static class PackageFile
{
    /// <param name="id">Name of the package, and what to get from it.</param>
    /// <param name="folder">The folder with the file that asks.</param>
    /// <param name="kinds">What to choose in the package, such as style or sass, with the best first.</param>
    /// <returns>A path without an extension if the package has none, or nothing if there is no such package.</returns>
    public static string? Find(string id, string folder, params string[] kinds)
    {
        var end = id.IndexOf('/', id.StartsWith('@') ? Math.Max(id.IndexOf('/') + 1, 1) : 0);
        var (name, rest) = end < 0 ? (id, "") : (id[..end], id[(end + 1)..]);
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
        {
            var package = Path.Combine(at, "node_modules", name);
            var about = Path.Combine(package, "package.json");
            if (!File.Exists(about))
            {
                continue;
            }

            var json = JsonNode.Parse(File.ReadAllText(about))!.AsObject();
            var file = Exported(json["exports"], rest == "" ? "." : $"./{rest}", kinds)
                ?? (rest != "" ? rest : kinds.Select(k => (string?)json[k]).FirstOrDefault(f => f is not null) ?? "index");
            return Path.GetFullPath(Path.Combine(package, file));
        }

        return null;
    }

    private static string? Exported(JsonNode? exports, string path, string[] kinds)
    {
        if (exports is not JsonObject paths || !paths.Any(p => p.Key.StartsWith('.')))
        {
            return path == "." ? Choose(exports, kinds) : null;
        }

        if (paths[path] is { } exact)
        {
            return Choose(exact, kinds);
        }

        foreach (var (pattern, target) in paths.Where(p => p.Key.Contains('*')).OrderByDescending(p => p.Key.Length))
        {
            var parts = pattern.Split('*');
            if (path.Length >= pattern.Length - 1 && path.StartsWith(parts[0], StringComparison.Ordinal) && path.EndsWith(parts[1], StringComparison.Ordinal))
            {
                return Choose(target, kinds)?.Replace("*", path[parts[0].Length..^parts[1].Length]);
            }
        }

        return null;
    }

    /// <summary>A file can be different for those who ask for CSS and for JavaScript.</summary>
    private static string? Choose(JsonNode? target, string[] kinds) => target switch
    {
        JsonValue file => (string?)file,
        JsonArray files => files.Select(f => Choose(f, kinds)).FirstOrDefault(f => f is not null),
        JsonObject choices => choices.Where(c => c.Key == "default" || kinds.Contains(c.Key)).Select(c => Choose(c.Value, kinds)).FirstOrDefault(f => f is not null),
        _ => null,
    };
}
