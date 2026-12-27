using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.ClearScript;
using Microsoft.ClearScript.V8;

namespace Pageside.Build;

/// <param name="Css">What the browser understands.</param>
/// <param name="Map">Where it comes from in Sass, if that is known.</param>
/// <param name="Files">What it was made from.</param>
internal sealed record StyleSheet(string Css, string? Map, IReadOnlyCollection<string> Files);

/// <summary>Makes CSS of Sass and Tailwind. They are npm packages that the app has in its package.json, and run in V8.</summary>
/// <param name="root">The folder of the app.</param>
/// <param name="esbuild">Makes one file of each of them.</param>
internal sealed partial class StyleSheets(string root, Esbuild esbuild) : IDisposable
{
    /// <summary>Where Tailwind looks for classes by itself.</summary>
    private static readonly string[] s_code = [".tsx", ".ts", ".jsx", ".js", ".mts", ".mjs", ".html"];

    private readonly ConcurrentDictionary<string, Lazy<Task<StyleSheet>>> _sheets = new();
    private readonly ConcurrentDictionary<string, (DateTime Changed, HashSet<string> Names)> _names = new();
    private readonly Dictionary<string, (V8ScriptEngine Engine, string Source, Dictionary<string, DateTime> Files, JsonObject About)> _tailwindSheets = [];
    private readonly Tool _sass = new("sass", "sass", root, esbuild);
    private readonly Tool _tailwind = new("tailwind", "tailwindcss", root, esbuild);

    /// <summary>The files that all of the CSS in the last build was made from.</summary>
    public IEnumerable<string> Files => _sheets.Values.Where(s => s.IsValueCreated && s.Value.IsCompletedSuccessfully).SelectMany(s => s.Value.Result.Files);

    /// <summary>Has to be called before a build, since files can have changed.</summary>
    public void Clear() => _sheets.Clear();

    /// <summary>Reads a file with CSS. The build for the server and the one for the browser get the same.</summary>
    public Task<StyleSheet> GetAsync(string path) => _sheets.GetOrAdd(path, path => new(() => ReadAsync(path))).Value;

    private async Task<StyleSheet> ReadAsync(string path)
    {
        var source = await File.ReadAllTextAsync(path);
        var sheet = Path.GetExtension(path) is ".scss" or ".sass" ? await CompileSassAsync(path, source) : new(source, null, [path]);
        var isOwn = !path.Replace('\\', '/').Contains("/node_modules/", StringComparison.Ordinal);
        return isOwn && TailwindSyntax().IsMatch(sheet.Css) && _tailwind.Version is not null ? await CompileTailwindAsync(path, sheet) : sheet;
    }

    private async Task<StyleSheet> CompileSassAsync(string path, string source)
    {
        var files = new HashSet<string> { path };
        var result = await _sass.RunAsync(engine =>
        {
            Func<string, string, string?> find = (id, from) => FindSass(id, Path.GetDirectoryName(new Uri(from).LocalPath)!) is { } file ? new Uri(file).AbsoluteUri : null;
            Func<string, string> read = url =>
            {
                var file = new Uri(url).LocalPath;
                files.Add(file);
                return Rebase(File.ReadAllText(file), Path.GetDirectoryName(file)!, Path.GetDirectoryName(path)!);
            };
            return Task.FromResult(engine.Invoke("compile", new Uri(path).AbsoluteUri, source, find, read));
        });
        if (result["error"] is { } error)
        {
            throw new SourceException((string)error!, new Uri((string)result["file"]!).LocalPath, (int)result["line"]!, (int)result["column"]!);
        }

        return new((string)result["css"]!, (string)result["map"]!, files);
    }

    /// <summary>Sass leaves out the extension, and the _ that a file starts with when it is only a part of others.</summary>
    private static string? FindSass(string id, string folder)
    {
        var path = id.StartsWith("file:", StringComparison.Ordinal) ? new Uri(id).LocalPath
            : id.StartsWith("pkg:", StringComparison.Ordinal) ? PackageFile.Find(id["pkg:".Length..], folder, "sass", "style")
            : FindSass(Path.GetFullPath(Path.Combine(folder, id))) is { } file ? file
            : PackageFile.Find(id, folder, "sass", "style");
        return path is null ? null : FindSass(path);
    }

    private static string? FindSass(string path)
    {
        var (folder, name) = (Path.GetDirectoryName(path)!, Path.GetFileName(path));
        string[] extensions = Path.GetExtension(name) is ".scss" or ".sass" or ".css" ? [""] : [".scss", ".sass", ".css"];
        return extensions.SelectMany(e => (string[])[$"{name}{e}", $"_{name}{e}"])
            .Concat(extensions.SelectMany(e => (string[])[$"{name}/_index{e}", $"{name}/index{e}"]))
            .Select(f => Path.Combine(folder, f)).FirstOrDefault(File.Exists);
    }

    private async Task<StyleSheet> CompileTailwindAsync(string path, StyleSheet sheet)
    {
        var folder = Path.GetDirectoryName(path)!;
        var names = new HashSet<string>();
        IReadOnlyCollection<string> code = [];
        var files = new ConcurrentDictionary<string, DateTime>();
        void Uses(string file) => files[file] = File.GetLastWriteTimeUtc(file);

        Func<string, string, Task<string>> load = async (id, from) =>
        {
            var file = id.StartsWith('.') || Path.IsPathRooted(id) || File.Exists(Path.Combine(from, id)) ? Path.GetFullPath(Path.Combine(from, id))
                : PackageFile.Find(id, from, "style") ?? throw new ClientBuildException($"There is no package '{id}' in package.json, which '{Name(path)}' imports.");
            file = !File.Exists(file) && File.Exists($"{file}.css") ? $"{file}.css" : file;
            if (!File.Exists(file))
            {
                throw new ClientBuildException($"There is no file '{id}', which '{Name(path)}' imports.");
            }

            Uses(file);
            var (at, content) = (Path.GetDirectoryName(file)!, await File.ReadAllTextAsync(file));
            return JsonSerializer.Serialize(new { path = file, @base = at, content = Rebase(content, at, folder) });
        };
        Func<string, string, Task<string>> bundle = async (id, from) =>
        {
            var module = await esbuild.BuildAsync(from, [("module", id)], ["--format=cjs", "--platform=browser", "--define:global=globalThis", "--define:process.env.NODE_ENV=\"production\""], []);
            foreach (var input in module.About["inputs"]!.AsObject().Select(i => Path.GetFullPath(Path.Combine(from, i.Key))).Where(File.Exists))
            {
                Uses(input);
            }

            return Encoding.UTF8.GetString(module.Files["module.js"]);
        };

        try
        {
            var result = await _tailwind.RunAsync(async engine =>
            {
                // Only the classes are new most of the time.
                if (!_tailwindSheets.TryGetValue(path, out var known) || known.Engine != engine || known.Source != sheet.Css
                    || known.Files.Any(f => File.GetLastWriteTimeUtc(f.Key) != f.Value))
                {
                    var about = (string)await (Task<object>)engine.Invoke("start", path, folder, sheet.Css, load, bundle);
                    _tailwindSheets[path] = known = (engine, sheet.Css, new(files), JsonNode.Parse(about)!.AsObject());
                }

                code = [.. FilesWithNames(known.About)];
                foreach (var file in code)
                {
                    names.UnionWith(NamesIn(file));
                }

                return JsonSerializer.Serialize(new { css = (string)engine.Invoke("build", path, JsonSerializer.Serialize(names)) });
            });
            return new((string)result["css"]!, null, [.. sheet.Files, .. _tailwindSheets[path].Files.Keys, .. code]);
        }
        catch (ScriptEngineException e)
        {
            // Tailwind doesn't say where the error is, but it often has what is wrong in quotes.
            var text = e.Message.StartsWith("Error: ", StringComparison.Ordinal) ? e.Message["Error: ".Length..] : e.Message;
            var lines = (await File.ReadAllTextAsync(path)).Split('\n');
            var word = Quoted().Match(text).Groups[1].Value;
            var line = word == "" ? -1 : Array.FindIndex(lines, l => l.Contains(word, StringComparison.Ordinal));
            throw new SourceException(text, path, Math.Max(line, 0) + 1, line < 0 ? 0 : lines[line].IndexOf(word, StringComparison.Ordinal));
        }
    }

    /// <summary>The files to look for classes in: the app's own, or what @source and source(…) say.</summary>
    private IEnumerable<string> FilesWithNames(JsonObject about)
    {
        IEnumerable<string> Find(JsonNode source)
        {
            var (folder, pattern) = ((string)source["base"]!, (string)source["pattern"]!);
            var path = Path.GetFullPath(Path.Combine(folder, pattern));
            return File.Exists(path) ? [path]
                : Directory.Exists(path) ? Glob.All(path).Where(f => s_code.Contains(Path.GetExtension(f)))
                : Glob.Find(folder, pattern).Files;
        }

        var sources = about["sources"]!.AsArray().Select(s => (IsLeftOut: (bool?)s!["negated"] == true, Files: Find(s))).ToList();
        var main = about["root"] switch
        {
            null => Glob.All(root).Where(f => s_code.Contains(Path.GetExtension(f))),
            JsonObject source => Find(source),
            // With source(none).
            _ => [],
        };
        return main.Concat(sources.Where(s => !s.IsLeftOut).SelectMany(s => s.Files)).Except(sources.Where(s => s.IsLeftOut).SelectMany(s => s.Files));
    }

    private HashSet<string> NamesIn(string file)
    {
        var changed = File.GetLastWriteTimeUtc(file);
        if (!_names.TryGetValue(file, out var known) || known.Changed != changed)
        {
            _names[file] = known = (changed, []);
            ClassNames.AddTo(known.Names, File.ReadAllText(file));
        }

        return known.Names;
    }

    private string Name(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>What a file has in url(…) starts from its own folder, and it becomes a part of a file that can be in another.</summary>
    private static string Rebase(string css, string from, string to) => from == to ? css : RelativeUrl().Replace(css, url =>
        $"url({url.Groups[1].Value}{Relative(Path.GetRelativePath(to, Path.Combine(from, url.Groups[2].Value)).Replace('\\', '/'))}{url.Groups[1].Value})");

    private static string Relative(string path) => path.StartsWith('.') ? path : $"./{path}";

    public void Dispose()
    {
        _sass.Dispose();
        _tailwind.Dispose();
    }

    // Values with : and $ are addresses and variables in Sass.
    [GeneratedRegex("""\burl\(\s*(["']?)(?![/#])([^"'():$#{}\s]+(?:[?#][^"'():$\s]*)?)\1\s*\)""")]
    private static partial Regex RelativeUrl();

    [GeneratedRegex("""@(?:import\s+(?:url\(\s*)?["']tailwindcss|(?:apply|reference|theme|tailwind|utility|variant|custom-variant|plugin|source|config)\b)|--(?:alpha|spacing|theme)\(|\btheme\(""")]
    private static partial Regex TailwindSyntax();

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex Quoted();

    /// <summary>One of the programs. It is started the first time that it is needed, and again when the app gets another version.</summary>
    private sealed class Tool(string name, string package, string root, Esbuild esbuild) : IDisposable
    {
        private readonly SemaphoreSlim _onlyOne = new(1);
        private V8ScriptEngine? _engine;
        private string? _version;

        public string? Version => Path.Combine(root, "node_modules", package, "package.json") is var about && File.Exists(about)
            ? (string?)JsonNode.Parse(File.ReadAllText(about))!["version"] : null;

        public async Task<JsonObject> RunAsync(Func<V8ScriptEngine, Task<object>> run)
        {
            var version = Version ?? throw new ClientBuildException($"The package '{package}' is missing. Write it under devDependencies in package.json.");
            await _onlyOne.WaitAsync();
            try
            {
                if (_engine is null || version != _version)
                {
                    _engine?.Dispose();
                    _engine = await JavaScript.StartAsync(esbuild, name, root, $"{version}-");
                    _version = version;
                }

                return JsonNode.Parse((string)await run(_engine))!.AsObject();
            }
            finally
            {
                _onlyOne.Release();
            }
        }

        public void Dispose() => _engine?.Dispose();
    }
}
