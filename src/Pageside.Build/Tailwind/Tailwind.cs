using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pageside.Compiler;
using Pageside.Engine;

namespace Pageside.Build;

/// <summary>
/// Makes the CSS for the classes that the app uses, with the version of Tailwind that it has in package.json. Tailwind itself runs in
/// Pageside.Engine. What is written for Node in its other packages, which look for files and classes, is here instead.
/// </summary>
/// <param name="root">The folder of the app.</param>
/// <param name="folder">Where files can be that only the build needs.</param>
/// <param name="bundle">Makes one script of a file and what it imports.</param>
internal sealed partial class Tailwind(string root, string folder, Func<BundleOptions, Task<Bundle>> bundle)
{
    /// <summary>Where it looks for classes by itself.</summary>
    private static readonly HashSet<string> s_code = [".tsx", ".ts", ".jsx", ".js", ".mts", ".mjs", ".cts", ".cjs", ".html"];

    /// <summary>What it looks in too, in a folder that somebody has written after @source.</summary>
    private static readonly HashSet<string> s_texts = [.. s_code, ".cs", ".csjsx", ".cshtml", ".razor", ".json", ".md", ".mdx", ".txt"];

    private readonly bool _isInstalled = File.Exists(Path.Combine(root, "node_modules/tailwindcss/package.json"));

    /// <summary>The files that the pages have imported since the last build began, and the CSS that has been made of them.</summary>
    private readonly ConcurrentDictionary<string, bool> _asked = new();
    private readonly ConcurrentDictionary<string, string> _made = new();

    // The rest is only used by the one that has the lock.
    private readonly Lock _onlyOne = new();
    private readonly Dictionary<string, Sheet> _sheets = [];
    private readonly Dictionary<string, (DateTime Changed, HashSet<string> Names)> _names = [];
    private JsEngine? _engine;

    /// <summary>A file with CSS, as Tailwind has read it.</summary>
    /// <param name="Files">The app's own files that it is made of, and when each was changed. When packages change, all of this is made again.</param>
    /// <param name="Places">Where to look for classes, as Tailwind writes it.</param>
    private sealed record Sheet(IReadOnlyDictionary<string, DateTime> Files, JsonObject Places)
    {
        /// <summary>Everything that has been found that can be a class.</summary>
        public HashSet<string> Names { get; } = [];

        public string? Css { get; set; }

        public bool IsSame => Files.All(f => File.GetLastWriteTimeUtc(f.Key) == f.Value);
    }

    /// <summary>The app's own files that the CSS is made of. Those that only have classes aren't there.</summary>
    public IEnumerable<string> Sources => _asked.Keys.SelectMany(path => _sheets.TryGetValue(path, out var sheet) ? sheet.Files.Keys : []);

    /// <summary>What the browser gets in place of a file, or nothing if there isn't anything for Tailwind in it.</summary>
    /// <remarks>
    /// The compiler has one thread for each processor, and Tailwind's plugins need them. So nothing waits here: the first time, the
    /// answer is empty, and <see cref="MakeAsync"/> tells that the pages have to be built again.
    /// </remarks>
    public string? Load(string path)
    {
        if (!_isInstalled || !IsForTailwind(path, []))
        {
            return null;
        }

        _asked[path] = true;
        return _made.GetValueOrDefault(path, "");
    }

    /// <summary>Whether there is something for Tailwind in a file, or in what it imports. Then all of it has to be read together.</summary>
    private static bool IsForTailwind(string path, HashSet<string> read)
    {
        if (!read.Add(path))
        {
            return false;
        }

        var css = File.ReadAllText(path);
        return Syntax().IsMatch(css) || Imports().Matches(css).Any(i => PackageStyles.Find(i.Groups[1].Value, Path.GetDirectoryName(path)!) is { } file && IsForTailwind(file, read));
    }

    /// <summary>Makes the CSS of the files that <see cref="Load"/> had no answer for.</summary>
    /// <returns>Whether there were any.</returns>
    /// <exception cref="ClientBuildException">There is something wrong in one of them.</exception>
    public async Task<bool> MakeAsync()
    {
        var missing = Missing();
        if (missing.Count > 0)
        {
            await Task.Run(() =>
            {
                lock (_onlyOne)
                {
                    foreach (var path in missing.Where(path => !_made.ContainsKey(path)))
                    {
                        _made[path] = Make(path);
                    }
                }
            });
        }

        return missing.Count > 0;
    }

    public bool HasMissing => Missing().Count > 0;

    private List<string> Missing() => [.. _asked.Keys.Where(path => !_made.ContainsKey(path))];

    /// <summary>Has to be called before each build, since the files can have changed. The CSS that the last one needed is made again.</summary>
    public async Task RefreshAsync()
    {
        _made.Clear();
        try
        {
            await MakeAsync();
        }
        catch (Exception e) when (e is ClientBuildException or IOException or UnauthorizedAccessException)
        {
            // If the pages still import the file, the same is said when they are built.
        }

        _asked.Clear();
    }

    private string Make(string path)
    {
        var engine = _engine ??= Start();
        // Most of the time, only the classes are new.
        if (!_sheets.TryGetValue(path, out var sheet) || !sheet.IsSame)
        {
            _sheets.Remove(path);
            sheet = Read(engine, path);
        }

        // All files are read first, since a name that is there already isn't given to Tailwind again.
        List<HashSet<string>> found = [.. FilesWithNames(sheet.Places).Select(NamesIn)];
        var added = found.SelectMany(names => names).Where(sheet.Names.Add).ToList();
        if (sheet.Css is null || added.Count > 0)
        {
            try
            {
                sheet.Css = Runtime.ToStr(engine.Invoke("build", path, JsonSerializer.Serialize(added)));
            }
            catch (JsException e)
            {
                _sheets.Remove(path);
                throw ToException(e, sheet.Files.Keys);
            }
        }

        _sheets[path] = sheet;
        return sheet.Css;
    }

    private JsEngine Start()
    {
        var version = (string)JsonNode.Parse(File.ReadAllText(Path.Combine(root, "node_modules/tailwindcss/package.json")))!["version"]!;
        // The newest of all is called 0.0.0-insiders.
        if (int.Parse(version.Split('.')[0]) is > 0 and < 4)
        {
            throw new ClientBuildException($"The app has Tailwind {version}, and it has to be version 4 or later. Get it with: dotnet pageside add tailwindcss --dev");
        }

        var engine = new JsEngine();
        engine.Execute(Script.Load(ServerScript.Compile("tailwind.js", Bundle(Resources.Read("tools/tailwind.js")).Files.Single().Code, folder)));
        return engine;
    }

    /// <summary>Lets Tailwind read a file with CSS, and what it imports.</summary>
    private Sheet Read(JsEngine engine, string path)
    {
        var files = new Dictionary<string, DateTime>();
        // This comes before the file is read, since somebody can write to it in the meantime.
        void Use(string file)
        {
            if (!file.Replace('\\', '/').Contains("/node_modules/", StringComparison.Ordinal))
            {
                files[file] = File.GetLastWriteTimeUtc(file);
            }
        }

        // The engine makes an error in JavaScript of it, which has lost the place.
        ClientBuildException? error = null;
        void Answer(string name, Func<string, string, string> answer) => engine.SetFunction(name, 2, a =>
        {
            try
            {
                return answer(Runtime.ToStr(a[0]), Runtime.ToStr(a[1]));
            }
            catch (ClientBuildException e)
            {
                error = e;
                throw;
            }
        });

        Use(path);
        var at = Path.GetDirectoryName(path)!;
        Answer("loadStylesheet", (id, from) =>
        {
            var file = PackageStyles.Find(id, from) ?? throw NotFound(id);
            Use(file);
            var folder = Path.GetDirectoryName(file)!;
            return JsonSerializer.Serialize(new { path = file, @base = folder, content = Rebase(File.ReadAllText(file), folder, at) });
        });
        Answer("loadScript", (id, from) =>
        {
            try
            {
                var bundle = Bundle($"globalThis.loaded = require({JsonSerializer.Serialize(id[0] == '.' ? Path.GetFullPath(Path.Combine(from, id)) : id)})");
                bundle.Modules.Keys.Where(File.Exists).ToList().ForEach(Use);
                return bundle.Files.Single().Code;
            }
            catch (ClientBuildException e) when (e.Errors.Any(error => error.Path == NameOf(Entry)))
            {
                throw NotFound(id);
            }
        });
        ClientBuildException NotFound(string id) =>
            BuildErrors.ToException([Place($"'{id}' can't be found.{(id[0] == '.' ? "" : " Is the package installed?")}", id, files.Keys)]);

        try
        {
            engine.Invoke("start", path, at, File.ReadAllText(path));
            return new(files, JsonNode.Parse(Runtime.ToStr(engine.Invoke("finish")))!.AsObject());
        }
        catch (JsException e)
        {
            throw error ?? ToException(e, files.Keys);
        }
    }

    private string Entry => Path.Combine(folder, ".tailwind.js");

    private Bundle Bundle(string script)
    {
        Files.Update(Entry, script);
        return bundle(new()
        {
            Entries = new Dictionary<string, string> { ["tailwind"] = Entry },
            IsScript = true,
            // What packages have for Node needs the rest of Node.
            Conditions = ["module", "browser", "production"],
            MainFields = ["browser", "module", "main"],
        }).GetAwaiter().GetResult();
    }

    /// <summary>The files to look for classes in: the app's own, or what @source and source(…) say.</summary>
    private IEnumerable<string> FilesWithNames(JsonObject places)
    {
        IEnumerable<string> Find(JsonNode place)
        {
            var (from, pattern) = ((string)place["base"]!, (string)place["pattern"]!);
            var path = Path.GetFullPath(Path.Combine(from, pattern));
            return File.Exists(path) ? [path]
                : Directory.Exists(path) ? Glob.All(path).Where(f => s_texts.Contains(Path.GetExtension(f)))
                : Glob.Find(from, pattern);
        }

        var sources = places["sources"]!.AsArray().Select(s => (IsLeftOut: (bool?)s!["negated"] == true, Files: Find(s))).ToLookup(s => s.IsLeftOut, s => s.Files);
        var own = places["root"] switch
        {
            null => Glob.All(root).Where(f => s_code.Contains(Path.GetExtension(f))),
            JsonObject place => Find(place),
            // After source(none).
            _ => [],
        };
        return own.Concat(sources[false].SelectMany(f => f)).Except(sources[true].SelectMany(f => f));
    }

    private HashSet<string> NamesIn(string file)
    {
        var changed = File.GetLastWriteTimeUtc(file);
        if (_names.TryGetValue(file, out var known) && known.Changed == changed)
        {
            return known.Names;
        }

        try
        {
            var names = new HashSet<string>();
            ClassNames.AddTo(names, File.ReadAllText(file));
            _names[file] = (changed, names);
            return names;
        }
        catch (IOException)
        {
            // An editor can be writing it, or have taken it away. Then the pages are built again soon.
            return [];
        }
    }

    private ClientBuildException ToException(JsException error, IEnumerable<string> files)
    {
        // It can have some of the file after it.
        var message = TypeOfError().Replace(error.Message, "").Split("\n\n")[0];
        return BuildErrors.ToException([SyntaxError().Match(message) is { Success: true } known && File.Exists(known.Groups[1].Value)
            ? At(known.Groups[1].Value, int.Parse(known.Groups[2].Value), int.Parse(known.Groups[3].Value), message[known.Length..])
            // Mostly, Tailwind only says what is wrong, and has what somebody has written in quotes.
            : Place(message, Quoted().Match(message) is { Success: true } quoted ? quoted.Groups[1].Value : null, files)]);
    }

    /// <summary>Finds an error by what is written there.</summary>
    /// <param name="files">The file that was built, and then those that it imports.</param>
    private BundleError Place(string message, string? word, IEnumerable<string> files)
    {
        var places = word is null ? [] : files.Where(f => f.EndsWith(".css", StringComparison.Ordinal))
            .SelectMany(f => File.ReadAllLines(f).Index().Where(l => l.Item.Contains(word, StringComparison.Ordinal)).Select(l => (File: f, Line: l.Index + 1, Column: l.Item.IndexOf(word, StringComparison.Ordinal) + 1))).ToList();
        // One that is only the name of a rule doesn't tell which of them it is.
        return places.Count == 0 || places.Count > 1 && word![0] == '@' && !word.Contains(' ') ? new(message, NameOf(files.First())) : At(places[0].File, places[0].Line, places[0].Column, message);
    }

    private BundleError At(string file, int line, int column, string message) => new(message, NameOf(file), line, column, File.ReadLines(file).ElementAtOrDefault(line - 1) ?? "");

    private string NameOf(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>What a file has in url(…) starts from its own folder, and it becomes a part of a file that can be in another.</summary>
    private static string Rebase(string css, string from, string to) => from == to ? css : RelativeUrl().Replace(css, url =>
        // Otherwise it starts with the name of a package.
        File.Exists(Path.Combine(from, url.Groups[2].Value)) && Path.GetRelativePath(to, Path.Combine(from, url.Groups[2].Value)).Replace('\\', '/') is var path
            ? $"url({url.Groups[1].Value}{(path[0] == '.' ? "" : "./")}{path}{url.Groups[3].Value}{url.Groups[1].Value})"
            : url.Value);

    [GeneratedRegex("""\burl\(\s*(["']?)(?![/#])([^"'():?#]+)([?#][^"'()]*)?\1\s*\)""")]
    private static partial Regex RelativeUrl();

    [GeneratedRegex("""@(?:import\s+(?:url\(\s*)?["']tailwindcss|(?:apply|reference|theme|tailwind|utility|variant|custom-variant|plugin|source|config)\b)|--(?:alpha|spacing|theme)\(|\btheme\(""")]
    private static partial Regex Syntax();

    [GeneratedRegex("""@import\s+(?:url\(\s*)?["']([^"':]+)["']""")]
    private static partial Regex Imports();

    [GeneratedRegex(@"\A(?:Css)?(?:Syntax)?Error: ")]
    private static partial Regex TypeOfError();

    [GeneratedRegex(@"\A(.+?):(\d+):(\d+): ")]
    private static partial Regex SyntaxError();

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex Quoted();
}
