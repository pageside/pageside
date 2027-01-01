using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pageside.Compiler;
using Pageside.Engine;

namespace Pageside.Build;

/// <summary>
/// Gives the app's CSS to PostCSS, if there is a postcss.config.mjs beside package.json. PostCSS and the plugins are packages from npm
/// that the app has. The compiler gets the CSS that they make.
/// </summary>
/// <param name="root">The folder of the app.</param>
/// <param name="folder">Where files can be that only the build needs.</param>
/// <param name="isDevelopment">Whether the build is for the one who writes the pages.</param>
/// <param name="bundle">Makes one script of a file and what it imports.</param>
internal sealed partial class PostCss(string root, string folder, bool isDevelopment, Func<BundleOptions, Task<Bundle>> bundle)
{
    /// <summary>What the file with the settings can be called.</summary>
    public const string ConfigPattern = "postcss.config.*";

    private static readonly string[] s_configs = [.. ((string[])["mjs", "js", "cjs", "ts", "mts", "cts"]).Select(e => $"postcss.config.{e}")];

    /// <summary>The files that the pages have imported since the last build began, and the CSS that has been made of them.</summary>
    private readonly ConcurrentDictionary<string, bool> _asked = new();
    private readonly ConcurrentDictionary<string, string> _made = new();
    private string? _config;

    // The rest is only used by the one that has the lock.
    private readonly Lock _onlyOne = new();
    private readonly Dictionary<string, Sheet> _sheets = [];
    private NodeHost? _host;
    private Dictionary<string, DateTime> _hostFiles = [];

    /// <param name="Css">What became of a file.</param>
    /// <param name="Files">The app's own files that it was made of, and when each was changed.</param>
    /// <param name="HasFolders">Whether it was made of all that is in some folder too, so that anything can have changed.</param>
    private sealed record Sheet(string Css, Dictionary<string, DateTime> Files, bool HasFolders);

    /// <summary>The app's own files that the CSS is made of, and those that have the settings and the plugins.</summary>
    public IEnumerable<string> Sources => _sheets.Where(s => _asked.ContainsKey(s.Key)).SelectMany(s => s.Value.Files.Keys).Concat(_hostFiles.Keys);

    /// <summary>What the browser gets in place of a file with CSS, or nothing if it gets the file itself.</summary>
    /// <remarks>
    /// The compiler has one thread for each processor, and it is needed to load the plugins. So nothing waits here: the first time, the
    /// answer is empty, and <see cref="MakeAsync"/> tells that the pages have to be built again.
    /// </remarks>
    public string? Load(string path)
    {
        if (_config is null)
        {
            return null;
        }

        _asked[path] = true;
        return _made.GetValueOrDefault(path, "");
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

    private List<string> Missing() => [.. _asked.Keys.Where(path => !_made.ContainsKey(path)).Order(StringComparer.Ordinal)];

    /// <summary>Has to be called before each build, since the files can have changed. The CSS that the last one needed is made again.</summary>
    public async Task RefreshAsync()
    {
        _made.Clear();
        _config = s_configs.Select(name => Path.Combine(root, name)).FirstOrDefault(File.Exists);
        if (_config is not null)
        {
            try
            {
                await MakeAsync();
            }
            catch (Exception e) when (e is ClientBuildException or IOException or UnauthorizedAccessException)
            {
                // If the pages still import the file, the same is said when they are built.
            }
        }

        _asked.Clear();
    }

    private string Make(string path)
    {
        if (_host is null || !_hostFiles.ContainsKey(_config!) || !IsSame(_hostFiles))
        {
            _sheets.Clear();
            _host = null;
            _host = Start(_config!);
        }

        if (_sheets.TryGetValue(path, out var known) && !known.HasFolders && IsSame(known.Files))
        {
            return known.Css;
        }

        // This comes before the file is read, since somebody can write to it in the meantime.
        var files = new Dictionary<string, DateTime> { [path] = File.GetLastWriteTimeUtc(path) };
        _host.Read.Clear();
        JsonElement result;
        try
        {
            result = _host.Invoke("__pagesideRun", NodeHost.Name(path), File.ReadAllText(path));
        }
        catch (ClientBuildException e) when (e.Files.Count == 0)
        {
            throw BuildErrors.ToException([Place(e.Message, e.Missing, [path])]);
        }

        if (result.TryGetProperty("error", out var error))
        {
            _sheets.Remove(path);
            throw ToException(error, [path, .. known?.Files.Keys.ToArray() ?? [], .. _host.Read]);
        }

        foreach (var file in result.GetProperty("files").EnumerateArray().Select(f => Path.GetFullPath(f.GetString()!)).Where(f => !NodeHost.IsInPackage(f)))
        {
            files.TryAdd(file, File.GetLastWriteTimeUtc(file));
        }

        var sheet = _sheets[path] = new(result.GetProperty("css").GetString()!, files, result.GetProperty("hasFolders").GetBoolean());
        return sheet.Css;
    }

    /// <summary>
    /// Stops the build when one of the app's own files would be copied only because a package has the address of it, since everybody can read
    /// what is copied. In CSS that a package has for itself, the compiler does the same. But what the plugins make looks as if all of it was
    /// the app's own, so here the app has to have written the address somewhere.
    /// </summary>
    /// <param name="copied">The files that the CSS has the addresses of.</param>
    /// <exception cref="ClientBuildException">A package has asked for one of them, and the app hasn't.</exception>
    public void Check(IEnumerable<string> copied)
    {
        if (_config is null || copied.Select(Path.GetFullPath).Where(f => !NodeHost.IsInPackage(f)).ToList() is not { Count: > 0 } files)
        {
            return;
        }

        lock (_onlyOne)
        {
            var sheets = _sheets.Where(s => _asked.ContainsKey(s.Key)).ToList();
            var addresses = sheets.SelectMany(AddressesIn).ToList();
            var errors = files.Where(file => !addresses.Exists(a => a.LeadsTo(file))).Select(file => new BundleError(
                $"'{NameOf(file)}' isn't copied for the browser, since only a package seems to ask for it. If the app needs it, write its address in url() in the app's own CSS.",
                sheets.Where(s => s.Value.Css.Contains(Path.GetFileName(file), StringComparison.Ordinal)).Select(s => NameOf(s.Key)).FirstOrDefault())).ToList();
            if (errors.Count > 0)
            {
                throw BuildErrors.ToException(errors);
            }
        }
    }

    /// <summary>The addresses that the app itself has written in what a file with CSS was made of.</summary>
    private IEnumerable<Address> AddressesIn(KeyValuePair<string, Sheet> sheet)
    {
        // Most plugins let an address start from the file that is built, wherever it is written. They tell which files that is made of, so
        // that could be any file. What the settings import, the app has chosen itself.
        var folder = Path.GetDirectoryName(sheet.Key)!;
        return sheet.Value.Files.Keys.Where(NodeHost.CanRead).Concat(_hostFiles.Keys).Distinct().Where(File.Exists)
            .SelectMany(f => Address.In(File.ReadAllText(f), Path.GetDirectoryName(f)!, folder))
            .Concat(_host!.Classes.Where(c => c.Contains("url(", StringComparison.Ordinal)).SelectMany(c => Address.In(c, folder)));
    }

    private static bool IsSame(Dictionary<string, DateTime> files) => files.All(f => File.GetLastWriteTimeUtc(f.Key) == f.Value);

    /// <summary>Loads the settings, and the plugins that are in them.</summary>
    private NodeHost Start(string config)
    {
        var host = new NodeHost(root, folder, isDevelopment, bundle);
        var name = NodeHost.Name(config);
        _hostFiles = new() { [config] = File.GetLastWriteTimeUtc(config) };
        Load("postcss");
        Load(name);
        host.Execute("run.js", Resources.Read("tools/postcss.js"));
        var settings = host.Invoke("__pagesideConfigure", name, isDevelopment ? "development" : "production");
        if (settings.TryGetProperty("error", out var error))
        {
            throw ToException(error, [config]);
        }

        foreach (var plugin in settings.GetProperty("names").EnumerateArray().Select(n => n.GetString()!))
        {
            Load(plugin);
        }

        return host;

        void Load(string id)
        {
            try
            {
                foreach (var file in host.Load(id[0] == '.' ? NodeHost.Name(Path.GetFullPath(id, root)) : id))
                {
                    _hostFiles.TryAdd(file, File.GetLastWriteTimeUtc(file));
                }
            }
            catch (ClientBuildException e) when (e.Files.Count == 0)
            {
                throw BuildErrors.ToException([Place(e.Message, e.Missing is null ? null : id, [config])]);
            }
        }
    }

    private ClientBuildException ToException(JsonElement error, IReadOnlyList<string> files)
    {
        // Tailwind can have some of the file after it.
        var message = error.GetProperty("message").GetString()!.Split("\n\n")[0];
        var line = error.TryGetProperty("line", out var known) ? known.GetInt32() : 0;
        // Tailwind only says that it is in the file, and has what somebody has written in quotes.
        return BuildErrors.ToException([line > 1 || line == 1 && error.GetProperty("column").GetInt32() > 1
            ? At(error.TryGetProperty("file", out var file) ? Path.GetFullPath(file.GetString()!) : files[0], line, error.GetProperty("column").GetInt32(), message)
            : Place(message, Quoted().Match(message) is { Success: true } quoted ? quoted.Groups[2].Value : null, files)]);
    }

    /// <summary>Finds an error by what is written there.</summary>
    /// <param name="files">The file that was built, and then those that it was made of.</param>
    private BundleError Place(string message, string? word, IReadOnlyList<string> files)
    {
        var places = word is null ? [] : files.Distinct().Where(f => f == files[0] || f.EndsWith(".css", StringComparison.Ordinal) && !NodeHost.IsInPackage(f) && File.Exists(f))
            .SelectMany(f => File.ReadAllLines(f).Index().Where(l => l.Item.Contains(word, StringComparison.Ordinal)).Select(l => (File: f, Line: l.Index + 1, Column: l.Item.IndexOf(word, StringComparison.Ordinal) + 1))).ToList();
        // One that is only the name of a rule doesn't tell which of them it is.
        return places.Count == 0 || places.Count > 1 && word![0] == '@' && !word.Contains(' ') ? new(message, NameOf(files[0])) : At(places[0].File, places[0].Line, places[0].Column, message);
    }

    private BundleError At(string file, int line, int column, string message) => new(message, NameOf(file), line, column, LineOf(file, line));

    /// <summary>What is on a line, if the plugins can read it. They can say that an error is in any file, and others can see what the build writes.</summary>
    private static string LineOf(string file, int line) => NodeHost.CanRead(file) && File.Exists(file) ? File.ReadLines(file).ElementAtOrDefault(line - 1) ?? "" : "";

    private string NameOf(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    [GeneratedRegex(@"(?<!\w)([`'])([^`']+)\1")]
    private static partial Regex Quoted();
}
