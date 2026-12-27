using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>
/// Puts the npm packages that an app's package.json asks for in node_modules. The versions are kept in package-lock.json, in
/// the same format as npm has, so other tools can read it. Scripts in the packages are never run.
/// </summary>
/// <param name="folder">The folder with package.json.</param>
/// <param name="cache">Where what has been downloaded is kept, if it isn't with the user's other files.</param>
internal sealed partial class PackageInstaller(string folder, string? cache = null)
{
    private const string Modules = "node_modules/";

    /// <summary>What a package is called in node_modules until all of it is there.</summary>
    private const string Unfinished = ".pageside-";

    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NewLine = "\n",
    };

    /// <summary>What the lock file keeps of what the registry says about a package.</summary>
    private static readonly string[] s_kept =
        ["dependencies", "optionalDependencies", "peerDependencies", "peerDependenciesMeta", "bin", "engines", "os", "cpu", "libc", "deprecated"];

    private readonly Registry _registry = new(folder, cache);

    /// <param name="isLocked">Whether it is an error if package-lock.json doesn't have what package.json asks for.</param>
    /// <returns>Whether anything was installed.</returns>
    public async Task<bool> InstallAsync(bool isLocked = false)
    {
        var modules = Path.Combine(folder, "node_modules");
        Directory.CreateDirectory(modules);
        // Two apps can start in the same folder at the same time, such as when tests run.
        await using var onlyOne = await LockAsync(Path.Combine(modules, ".pageside.lock"));
        foreach (var unfinished in Directory.GetDirectories(modules, $"{Unfinished}*"))
        {
            // Something stopped the installation that it belongs to.
            Directory.Delete(unfinished, recursive: true);
        }

        var about = Read(Path.Combine(folder, "package.json")) ?? throw new ClientBuildException($"There is no package.json in '{folder}'.");
        var lockPath = Path.Combine(folder, "package-lock.json");
        var known = Read(lockPath)?["packages"] as JsonObject;
        var packages = known;
        if (packages is null || !HasSameWishes(about, packages[""] as JsonObject) || !FollowsOverrides(about, packages))
        {
            if (isLocked)
            {
                throw new ClientBuildException(known is null
                    ? "There is no package-lock.json that Pageside can read. It has the versions that the app has been tried with. Run the app on your own computer, and check in the file."
                    : "package-lock.json doesn't have what package.json asks for. Run the app on your own computer, and check in the file.");
            }

            packages = await ResolveAsync(about, known ?? []);
            var locked = new JsonObject { ["lockfileVersion"] = 3, ["requires"] = true, ["packages"] = packages };
            if (about["name"] is { } name)
            {
                locked.Insert(0, "name", name.DeepClone());
            }

            Files.Update(lockPath, locked.ToJsonString(s_json) + "\n");
        }

        // Its name decides where a package ends up, and packages can ask for others.
        if (packages.FirstOrDefault(p => p.Key != "" && p.Value!["link"] is null && !InModules().IsMatch(p.Key)).Key is { } outside)
        {
            throw new ClientBuildException($"Pageside can only install packages in node_modules, and package-lock.json has '{outside}'.");
        }

        // What is in a package's own node_modules has to come after the package, and has to come again when the package does.
        var missing = new List<List<KeyValuePair<string, JsonNode?>>>();
        var isNew = new HashSet<string>();
        var isSkipped = new HashSet<string>();
        foreach (var level in packages.Where(p => p.Key != "" && p.Value!["link"] is null).GroupBy(p => p.Key.Split(Modules).Length).OrderBy(g => g.Key))
        {
            missing.Add([]);
            foreach (var (path, package) in level)
            {
                var parent = path.LastIndexOf($"/{Modules}", StringComparison.Ordinal) is var end and > 0 ? path[..end] : "";
                if (isSkipped.Contains(parent) || !IsForThisComputer(package!))
                {
                    isSkipped.Add(path);
                }
                // Some packages have others with them, which npm marks in the lock file.
                else if (package!["inBundle"] is null && (isNew.Contains(parent) || !IsInstalled(path, package)))
                {
                    isNew.Add(path);
                    missing[^1].Add(new(path, package));
                }
            }
        }

        foreach (var level in missing)
        {
            await Parallel.ForEachAsync(level, async (package, _) => await UnpackAsync(package.Key, package.Value!));
        }

        Prune("node_modules", packages);
        return isNew.Count > 0;
    }

    private static async Task<FileStream> LockAsync(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 1200)
            {
                await Task.Delay(100);
            }
        }
    }

    private static JsonObject? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new ClientBuildException($"'{path}' can't be read. {e.Message}");
        }
    }

    private static readonly string[] s_wishes = ["dependencies", "devDependencies", "optionalDependencies"];

    private static bool HasSameWishes(JsonObject about, JsonObject? locked) =>
        locked is not null && s_wishes.All(kind => Pairs(about[kind]).OrderBy(p => p.Key).SequenceEqual(Pairs(locked[kind]).OrderBy(p => p.Key)));

    /// <summary>The lock file doesn't say which overrides it was made with, so the versions are compared instead.</summary>
    private static bool FollowsOverrides(JsonObject about, JsonObject packages) =>
        (about["overrides"] as JsonObject ?? []).Where(o => o.Value is JsonValue).All(o => packages
            .Where(p => p.Key != "" && p.Value!["version"] is not null && NameOf(p.Key) == o.Key)
            // The app's own wish comes before an override.
            .Where(p => p.Key != Modules + o.Key || !s_wishes.Any(kind => about[kind]?[o.Key] is not null))
            .All(p => Accepts((string)o.Value!, p.Value!)));

    private static IEnumerable<KeyValuePair<string, string>> Pairs(JsonNode? node) =>
        (node as JsonObject ?? []).Select(p => KeyValuePair.Create(p.Key, (string)p.Value!));

    /// <summary>Chooses versions, and where they go. What the lock file has is kept when it still fits.</summary>
    private async Task<JsonObject> ResolveAsync(JsonObject about, JsonObject known)
    {
        var overrides = (about["overrides"] as JsonObject ?? []).ToDictionary(
            o => o.Key,
            o => o.Value is JsonValue range ? (string)range! : throw new ClientBuildException($"Pageside can't read the override for '{o.Key}' in package.json. It has to be a version."));
        var placed = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);
        var wishes = new Queue<Wish>();

        void Add(string parent, JsonObject package, bool isOptional)
        {
            void AddAll(string kind, bool isPeer, Func<string, bool> isOptionalToo)
            {
                foreach (var (name, range) in Pairs(package[kind]))
                {
                    var wish = Wish.For(parent, name, parent == "" ? range : overrides.GetValueOrDefault(name, range)) with
                    {
                        IsPeer = isPeer,
                        IsOptional = isOptional || isOptionalToo(name),
                    };
                    wishes.Enqueue(wish);
                    if (Known(wish) is null)
                    {
                        // It is needed soon, and the others don't have to wait for it.
                        _ = _registry.GetAsync(wish.Package).ContinueWith(t => t.Exception, TaskScheduler.Default);
                    }
                }
            }

            AddAll("dependencies", isPeer: false, name => package["optionalDependencies"]?[name] is not null);
            AddAll("optionalDependencies", isPeer: false, _ => true);
            if (parent == "")
            {
                AddAll("devDependencies", isPeer: false, _ => false);
            }
            else
            {
                AddAll("peerDependencies", isPeer: true, _ => false);
            }
        }

        JsonObject? Known(Wish wish) => VersionRange.TryParse(wish.Range, out var range)
            ? known.Where(p => p.Key != "" && p.Value!["inBundle"] is null && ((string?)p.Value!["name"] ?? NameOf(p.Key)) == wish.Package)
                .Select(p => (Package: p.Value!.AsObject(), Version: Version((string?)p.Value!["version"])))
                .Where(p => p.Version is not null && range.Accepts(p.Version))
                .OrderByDescending(p => p.Version).FirstOrDefault().Package
            : null;

        Wish? NextWish()
        {
            if (wishes.Count == 0)
            {
                // One that was placed late can be in the way for a package that already had found another version.
                foreach (var (parent, package) in placed)
                {
                    foreach (var (name, range) in Pairs(package["dependencies"]).Where(d => package["optionalDependencies"]?[d.Key] is null))
                    {
                        var wish = Wish.For(parent, name, overrides.GetValueOrDefault(name, range)) with { IsOptional = package["optional"] is not null };
                        if (Find(placed, parent, name) is not { } found || !Accepts(wish.Range, placed[found]))
                        {
                            wishes.Enqueue(wish);
                        }
                    }
                }
            }

            return wishes.TryDequeue(out var next) ? next : null;
        }

        Add("", about, isOptional: false);
        while (NextWish() is { } wish)
        {
            var isMetaOptional = wish.IsPeer && (bool?)placed[wish.Parent]["peerDependenciesMeta"]?[wish.Name]?["optional"] == true;
            var found = Find(placed, wish.Parent, wish.Name);
            if (found is null && isMetaOptional)
            {
                continue;
            }

            JsonObject package;
            try
            {
                package = found is not null && (wish.IsPeer || Accepts(wish.Range, placed[found]))
                    ? placed[found]
                    : Known(wish)?.DeepClone().AsObject() ?? await ChooseAsync(wish);
            }
            catch (ClientBuildException) when (wish.IsOptional)
            {
                continue;
            }

            var peers = wish.IsPeer ? [] : Pairs(package["peerDependencies"]).Select(p => p.Key).ToList();
            if (peers.Count > 0 && !wish.IsLate && wish.Parent != "")
            {
                // It has to find the same peers as the one that wants it, so they are placed first.
                wishes.Enqueue(wish with { IsLate = true });
                continue;
            }

            bool HasPeersAt(string path) => peers.TrueForAll(p => Find(placed, wish.Parent, p) is not { } peer || peer == (Find(placed, path, p) ?? peer));
            if (found is not null && package == placed[found] && HasPeersAt(found))
            {
                // The app chooses the version of a peer, such as react, so that isn't compared.
                if (package["optional"] is not null && !wish.IsOptional && !isMetaOptional)
                {
                    package.Remove("optional");
                    Add(found, package, isOptional: false);
                }

                continue;
            }

            var path = Modules + wish.Name;
            if (placed.ContainsKey(path) || !HasPeersAt(path))
            {
                path = $"{wish.Parent}/{path}";
            }

            package = package.DeepClone().AsObject();
            package.Remove("optional");
            if (wish.IsOptional)
            {
                package["optional"] = true;
            }

            placed[path] = package;
            Add(path, package, wish.IsOptional);
        }

        var root = new JsonObject();
        foreach (var name in (string[])["name", "version", .. s_wishes])
        {
            if (about[name] is { } value)
            {
                root[name] = value.DeepClone();
            }
        }

        var all = new JsonObject { [""] = root };
        foreach (var (path, package) in placed)
        {
            all[path] = package;
        }

        return all;
    }

    /// <summary>Where a package finds another, as Node and esbuild look for it.</summary>
    private static string? Find(SortedDictionary<string, JsonObject> placed, string from, string name)
    {
        for (var at = from; at != ""; at = at.LastIndexOf($"/{Modules}", StringComparison.Ordinal) is var end and > 0 ? at[..end] : "")
        {
            if (placed.ContainsKey($"{at}/{Modules}{name}"))
            {
                return $"{at}/{Modules}{name}";
            }
        }

        return placed.ContainsKey(Modules + name) ? Modules + name : null;
    }

    private async Task<JsonObject> ChooseAsync(Wish wish)
    {
        if (wish.Range.Contains(':') || wish.Range.Contains('/'))
        {
            throw new ClientBuildException($"Pageside can only install packages from a registry, and '{wish.Name}' is '{wish.Range}' in package.json.");
        }

        var package = await _registry.GetAsync(wish.Package);
        var versions = package["versions"]!.AsObject();
        var latest = (string?)package["dist-tags"]?["latest"];
        string? chosen;
        if (VersionRange.TryParse(wish.Range, out var range))
        {
            chosen = Version(latest) is { } newest && range.Accepts(newest)
                ? latest
                : versions.Select(v => (v.Key, Version: Version(v.Key), IsDeprecated: v.Value!["deprecated"] is not null))
                    .Where(v => v.Version is not null && range.Accepts(v.Version))
                    .OrderBy(v => v.IsDeprecated).ThenByDescending(v => v.Version).FirstOrDefault().Key;
        }
        else
        {
            // A name of a version, such as next.
            chosen = (string?)package["dist-tags"]?[wish.Range];
        }

        var manifest = (chosen is null ? null : versions[chosen]) ?? throw new ClientBuildException(
            $"There is no version of '{wish.Name}' that fits '{wish.Range}', which {(wish.Parent == "" ? "package.json" : NameOf(wish.Parent))} asks for.");
        var entry = new JsonObject
        {
            ["version"] = chosen,
            ["resolved"] = manifest["dist"]!["tarball"]!.DeepClone(),
            ["integrity"] = manifest["dist"]!["integrity"]?.DeepClone(),
        };
        if (wish.Package != wish.Name)
        {
            entry["name"] = wish.Package;
        }

        foreach (var name in s_kept)
        {
            if (manifest[name] is { } value)
            {
                entry[name] = value.DeepClone();
            }
        }

        return entry;
    }

    /// <summary>A name of a version, such as next, was looked up when the package was chosen.</summary>
    private static bool Accepts(string range, JsonNode package) =>
        !VersionRange.TryParse(range, out var accepted) || accepted.Accepts(Version((string?)package["version"])!);

    /// <summary>The name of a package that is in a folder in node_modules.</summary>
    public static string NameOf(string path) => path[(path.LastIndexOf(Modules, StringComparison.Ordinal) + Modules.Length)..];

    private static PackageVersion? Version(string? text) => text is not null && PackageVersion.TryParse(text, out var version) ? version : null;

    private static bool IsForThisComputer(JsonNode package) =>
        Fits(package["os"], Platform.System) && Fits(package["cpu"], Platform.Processor)
        && (!OperatingSystem.IsLinux() || Fits(package["libc"], RuntimeInformation.RuntimeIdentifier.Contains("musl") ? "musl" : "glibc"));

    /// <summary>The list has what a package is for, such as linux, or what it isn't for, such as !win32.</summary>
    private static bool Fits(JsonNode? list, string name)
    {
        var names = list is JsonArray array ? [.. array.Select(n => (string)n!)] : list is null ? [] : new[] { (string)list! };
        return !names.Contains($"!{name}") && (names.All(n => n.StartsWith('!')) || names.Contains(name));
    }

    private bool IsInstalled(string path, JsonNode package) =>
        Read(Path.Combine(folder, path, "package.json")) is { } installed && (string?)installed["version"] == (string?)package["version"];

    private async Task UnpackAsync(string path, JsonNode package)
    {
        var name = (string?)package["name"] ?? NameOf(path);
        var tarball = await _registry.DownloadAsync(name, (string?)package["resolved"] ?? "", (string?)package["integrity"] ?? "");

        // It gets its name when all of it is there, so a package is never half installed.
        var unfinished = Path.Combine(folder, "node_modules", $"{Unfinished}{Guid.NewGuid():N}") + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(unfinished);
        await using (var content = new GZipStream(File.OpenRead(tarball), CompressionMode.Decompress))
        await using (var tar = new TarReader(content))
        {
            while (await tar.GetNextEntryAsync() is { } entry)
            {
                // The files are in a folder that most often is called package.
                var file = Path.GetFullPath(Path.Combine(unfinished, entry.Name[(entry.Name.IndexOf('/') + 1)..]));
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                {
                    continue;
                }

                if (!file.StartsWith(unfinished, StringComparison.Ordinal))
                {
                    throw new ClientBuildException($"'{name}' has a file that would end up outside its folder, '{entry.Name}'.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await entry.ExtractToFileAsync(file, overwrite: true);
            }
        }

        var target = Path.Combine(folder, path);
        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.Move(unfinished, target);
    }

    /// <summary>Takes away packages that aren't in the lock file, since others could find them by mistake.</summary>
    private void Prune(string modules, JsonObject packages)
    {
        foreach (var name in Folders(modules).SelectMany(f => f.StartsWith('@') ? Folders($"{modules}/{f}").Select(p => $"{f}/{p}") : [f]))
        {
            // Pageside has a folder of its own there.
            if (name.StartsWith("@pageside/", StringComparison.Ordinal))
            {
                continue;
            }

            if (packages.ContainsKey($"{modules}/{name}"))
            {
                Prune($"{modules}/{name}/node_modules", packages);
            }
            else
            {
                Directory.Delete(Path.Combine(folder, modules, name), recursive: true);
            }
        }

        // A link leads to a folder that somebody works in.
        IEnumerable<string> Folders(string path) => new DirectoryInfo(Path.Combine(folder, path)) is { Exists: true } directory
            ? directory.GetDirectories().Where(d => d.LinkTarget is null && !d.Name.StartsWith('.')).Select(d => d.Name)
            : [];
    }

    [GeneratedRegex(@"^(?:(?:^|/)node_modules/(?:@[\w~-][\w.~-]*/)?[\w~-][\w.~-]*)+$", RegexOptions.ECMAScript)]
    private static partial Regex InModules();

    /// <summary>What a package asks for.</summary>
    /// <param name="Parent">Where the package is that asks, or nothing for the app.</param>
    /// <param name="Name">The name it is imported by.</param>
    /// <param name="Package">Its name in the registry.</param>
    /// <param name="Range">Which versions are accepted.</param>
    private sealed record Wish(string Parent, string Name, string Package, string Range)
    {
        public bool IsPeer { get; init; }
        public bool IsOptional { get; init; }
        public bool IsLate { get; init; }

        public static Wish For(string parent, string name, string range)
        {
            // "a": "npm:b@1" gives the package b another name.
            var target = range.StartsWith("npm:", StringComparison.Ordinal) ? range["npm:".Length..] : null;
            return target is null ? new(parent, name, name, range)
                : target.LastIndexOf('@') is var at and > 0 ? new(parent, name, target[..at], target[(at + 1)..])
                : new(parent, name, target, "*");
        }
    }
}
