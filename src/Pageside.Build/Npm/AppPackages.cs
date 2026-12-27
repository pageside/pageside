using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>Changes which npm packages an app has: in package.json, in package-lock.json and in node_modules.</summary>
/// <param name="folder">The folder with package.json.</param>
/// <param name="cache">Where what has been downloaded is kept, if it isn't with the user's other files.</param>
internal sealed partial class AppPackages(string folder, string? cache = null)
{
    private const string Dependencies = "dependencies";
    private const string DevDependencies = "devDependencies";

    private readonly string _package = Path.Combine(folder, "package.json");
    private readonly string _lock = Path.Combine(folder, "package-lock.json");

    /// <summary>Adds packages, or changes their versions if the app already has them.</summary>
    /// <param name="packages">Names, that can have a version as in button@1.2.0, button@^1 and button@next.</param>
    /// <param name="isForDevelopment">Whether they aren't used in the pages, such as types.</param>
    /// <returns>The names of the packages, with the versions that were chosen.</returns>
    public async Task<IReadOnlyList<(string Name, string Version)>> AddAsync(IEnumerable<string> packages, bool isForDevelopment = false)
    {
        var registry = new Registry(folder, cache);
        var wishes = await Task.WhenAll(packages.Select(async package =>
        {
            if (Package().Match(package) is not { Success: true } match)
            {
                throw new ClientBuildException($"'{package}' is not a package. Write a name, or a name and a version such as button@1.2.0.");
            }

            var (name, version) = (match.Groups[1].Value, match.Groups[2].Success ? match.Groups[2].Value : "latest");
            if (!VersionRange.TryParse(version, out _))
            {
                // Newer versions that work in the same way are accepted later on.
                version = (string?)(await registry.GetAsync(name))["dist-tags"]?[version] is { } chosen ? $"^{chosen}"
                    : throw new ClientBuildException($"There is no version '{version}' of '{name}'.");
            }

            return (Name: name, Version: version);
        }));

        await ChangeAsync(about =>
        {
            foreach (var (name, version) in wishes)
            {
                var section = isForDevelopment || about[Dependencies]?[name] is null && about[DevDependencies]?[name] is not null ? DevDependencies : Dependencies;
                Remove(about, name);
                var others = about[section] as JsonObject ?? [];
                about[section] = new JsonObject(others.Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))
                    .Append(new(name, version)).OrderBy(p => p.Key, StringComparer.Ordinal));
            }
        });

        var installed = JsonNode.Parse(await File.ReadAllTextAsync(_lock))!["packages"]!;
        return [.. wishes.Select(w => (w.Name, (string)installed[$"node_modules/{w.Name}"]!["version"]!))];
    }

    /// <summary>Takes away packages, and those that only they needed.</summary>
    public Task RemoveAsync(IEnumerable<string> names) => ChangeAsync(about =>
    {
        foreach (var name in names)
        {
            if (!Remove(about, name))
            {
                throw new ClientBuildException($"'{name}' is not in package.json.");
            }
        }
    });

    private static bool Remove(JsonObject about, string name)
    {
        var isFound = false;
        foreach (var section in (string[])[Dependencies, DevDependencies, "optionalDependencies"])
        {
            isFound |= about[section] is JsonObject packages && packages.Remove(name);
        }

        return isFound;
    }

    private async Task ChangeAsync(Action<JsonObject> change)
    {
        if (!File.Exists(_package) && Directory.GetFiles(folder, "*.csproj").Length == 0)
        {
            throw new ClientBuildException($"There is no app in '{folder}'. Go to the folder with the project file first.");
        }

        var before = File.Exists(_package) ? await File.ReadAllTextAsync(_package) : null;
        var lockBefore = File.Exists(_lock) ? await File.ReadAllTextAsync(_lock) : null;
        JsonObject about;
        try
        {
            about = JsonNode.Parse(before ?? "{}")!.AsObject();
            change(about);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new ClientBuildException($"'{_package}' can't be read. {e.Message}");
        }

        Files.Update(_package, Format(about, before ?? "\n"));
        try
        {
            await new PackageInstaller(folder, cache).InstallAsync();
        }
        catch
        {
            // The app works as it did before.
            Restore(_package, before);
            Restore(_lock, lockBefore);
            throw;
        }
    }

    private static void Restore(string path, string? content)
    {
        if (content is not null)
        {
            Files.Update(path, content);
        }
        else
        {
            File.Delete(path);
        }
    }

    /// <summary>The same indentation and line endings as before, so that only what has changed is seen as changed.</summary>
    private static string Format(JsonObject about, string before)
    {
        var indent = Indent().Match(before) is { Success: true } match ? match.Groups[1].Value : "  ";
        var newLine = before.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return about.ToJsonString(new()
        {
            WriteIndented = true,
            IndentCharacter = indent[0],
            IndentSize = indent.Length,
            NewLine = newLine,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }) + (before.EndsWith('\n') ? newLine : "");
    }

    [GeneratedRegex(@"^((?:@[\w~-][\w.~-]*/)?[\w~-][\w.~-]*)(?:@([^@/:]+))?$", RegexOptions.ECMAScript)]
    private static partial Regex Package();

    [GeneratedRegex(@"\n( +|\t+)\S")]
    private static partial Regex Indent();
}
