using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pageside.Compiler;
using Pageside.Engine;

namespace Pageside.Build;

/// <summary>
/// Runs packages from npm that are written for Node, such as the plugins of PostCSS. They run in Pageside.Engine, with a small part of
/// what Node has from tools/node.js. They can read some files, but not write, start programs or reach the network.
/// </summary>
internal sealed partial class NodeHost
{
    /// <summary>
    /// What the scripts can read of the app's own files. What they read can end up in the CSS, which everyone can see, and a package can ask
    /// for any file, also in its CSS. So it is only what the browser gets anyway, and settings that have no secrets.
    /// </summary>
    private static readonly HashSet<string> s_kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ".css", ".pcss", ".postcss", ".scss", ".sass", ".less", ".map", ".html", ".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx",
        ".svg", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".ico", ".woff", ".woff2", ".ttf", ".otf", ".eot",
    };

    private static readonly HashSet<string> s_settings = new(StringComparer.OrdinalIgnoreCase)
    {
        "package.json", "tsconfig.json", "jsconfig.json", ".browserslistrc", "browserslist", ".cssnanorc", ".cssnanorc.json",
    };

    private readonly string _root;
    private readonly string _folder;
    private readonly Func<BundleOptions, Task<Bundle>> _bundle;
    private readonly JsEngine _engine = new();
    private readonly ClassSearch _classes = new();
    private readonly Dictionary<string, string> _aliases = [];
    private readonly string _postCss;

    /// <summary>What went wrong while a script waited for an answer. The engine makes another error of it, which has lost the place.</summary>
    private ClientBuildException? _error;

    /// <param name="root">The folder of the app.</param>
    /// <param name="folder">Where files can be that only the build needs.</param>
    /// <param name="isDevelopment">What NODE_ENV says.</param>
    /// <param name="bundle">Makes one script of a file and what it imports.</param>
    public NodeHost(string root, string folder, bool isDevelopment, Func<BundleOptions, Task<Bundle>> bundle)
    {
        (_root, _folder, _bundle) = (root, Path.Combine(folder, ".node"), bundle);
        Directory.CreateDirectory(_folder);
        Answer("__pagesideSettings", _ => JsonSerializer.Serialize(new { root = Name(root), isWindows = OperatingSystem.IsWindows(), mode = isDevelopment ? "development" : "production" }));
        Answer("__pagesideStat", a => new FileInfo(a[0]) is { Exists: true } file ? Stat(true, file.Length, file) : new DirectoryInfo(a[0]) is { Exists: true } at ? Stat(false, 0, at) : "");
        Answer("__pagesideRead", a =>
        {
            if (!CanRead(a[0]))
            {
                throw new UnauthorizedAccessException(WhyNot(a[0]));
            }

            Read.Add(Path.GetFullPath(a[0]));
            using var file = Files.Open(a[0]);
            using var bytes = new MemoryStream();
            file.CopyTo(bytes);
            return ToText(bytes.ToArray(), a[1]);
        });
        Answer("__pagesideWhyNot", a => CanRead(a[0]) ? "" : WhyNot(a[0]));
        Answer("__pagesideList", a => JsonSerializer.Serialize(Directory.EnumerateFileSystemEntries(a[0]).Select(Path.GetFileName).Order(StringComparer.Ordinal)));
        Answer("__pagesideHash", a => ToText(CryptographicOperations.HashData(new HashAlgorithmName(a[0].Replace("-", "").ToUpperInvariant()), Encoding.Latin1.GetBytes(a[1])), "latin1"));
        Answer("__pagesideScan", a => JsonSerializer.Serialize(_classes.Find(JsonSerializer.Deserialize<ClassSearch.Source[]>(a[0], JsonSerializerOptions.Web)!)));
        Answer("__pagesideLoad", a => Bundle(a[0]).Code);

        // What plugins write in the console isn't shown.
        WebFunctions.AddTo(_engine, (_, _) => { });
        var node = Path.Combine(_folder, "node.js");
        Files.Update(node, Resources.Read("tools/node.js"));
        Execute("node.js", bundle(Options(node)).GetAwaiter().GetResult().Files.Single().Code);
        foreach (var name in Runtime.ToStr(_engine.Execute("Object.keys(__pagesideNode).join()")).Split(','))
        {
            _aliases[$"{name}$"] = _aliases[$"node:{name}$"] = Shared(name);
        }

        _postCss = Shared("postcss");

        static string Stat(bool isFile, long size, FileSystemInfo file) =>
            JsonSerializer.Serialize(new { isFile, size, mtimeMs = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds() });
    }

    /// <summary>The files that the scripts have read.</summary>
    public List<string> Read { get; } = [];

    /// <summary>What can be a class in the app's own files.</summary>
    public IEnumerable<string> Classes => _classes.Own;

    /// <summary>Runs a script that is Pageside's own.</summary>
    public void Execute(string name, string source) => _engine.Execute(Script.Load(ServerScript.Compile(name, source, _folder)));

    /// <summary>Loads a package, or a file of the app. The .NET code that it becomes is kept until the next time.</summary>
    /// <returns>The app's own files that it is made of.</returns>
    /// <exception cref="ClientBuildException">It can't be found, or there is something wrong in it.</exception>
    public IReadOnlyList<string> Load(string id)
    {
        var (code, files) = Bundle(id);
        try
        {
            Execute($"{NotInNames().Replace(id.StartsWith(Name(_root), StringComparison.Ordinal) ? id[Name(_root).Length..] : id, "_")}.js", code);
        }
        catch (JsException e)
        {
            throw _error ?? new ClientBuildException(e.Message);
        }

        return files;
    }

    /// <summary>Calls a function in tools/postcss.js, and gives what it answers when all promises are done.</summary>
    /// <exception cref="ClientBuildException">What a script asked for couldn't be found, or had something wrong in it.</exception>
    public JsonElement Invoke(string name, params string[] arguments)
    {
        _error = null;
        _engine.Invoke(name, arguments);
        var answer = JsonDocument.Parse(Runtime.ToStr(_engine.Invoke("__pagesideFinish"))).RootElement;
        return _error is not null && answer.TryGetProperty("error", out _) ? throw _error : answer;
    }

    /// <summary>Writes a module that all have in common.</summary>
    private string Shared(string name)
    {
        var file = Path.Combine(_folder, "shared", $"{NotInNames().Replace(name, "_")}.js");
        Files.Update(file, $"module.exports = __pagesideRequire({JsonSerializer.Serialize(name)})");
        return Name(file);
    }

    private static BundleOptions Options(string entry) => new()
    {
        Entries = new Dictionary<string, string> { ["module"] = entry },
        IsScript = true,
        Conditions = ["node"],
        MainFields = ["main", "module"],
    };

    private (string Code, IReadOnlyList<string> Files) Bundle(string id)
    {
        // Each has a file of its own, since what has been read of a file is remembered.
        var entry = Path.Combine(_folder, $"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16]}.js");
        Files.Update(entry, $"__pagesideLoaded.set({JsonSerializer.Serialize(id)}, require({JsonSerializer.Serialize(id)}))");
        string? first = null;
        try
        {
            var bundle = _bundle(Options(entry) with
            {
                // There is only one PostCSS, also for the plugins.
                Aliases = id == "postcss" ? _aliases : new Dictionary<string, string>(_aliases) { ["postcss$"] = _postCss },
                Load = path =>
                {
                    // The next one after the entry is what the script has asked for. What that imports, the bundler takes care of.
                    if (Path.GetFileName(path) != Path.GetFileName(entry) && Interlocked.CompareExchange(ref first, path, null) is null && !CanRead(path.Split('?')[0]))
                    {
                        throw new ClientBuildException(WhyNot(path));
                    }

                    return LoadModule(path);
                },
            }).GetAwaiter().GetResult();
            return (bundle.Files.Single().Code, [.. bundle.Modules.Keys.Where(file => !IsInPackage(file) && File.Exists(file))]);
        }
        catch (ClientBuildException e) when (e.Files.Contains(Path.GetRelativePath(_root, entry).Replace('\\', '/')))
        {
            throw new ClientBuildException($"'{id}' can't be found. Is the package installed?") { Missing = id };
        }
    }

    /// <summary>What a module has in Node, but not in one large script.</summary>
    private static string? LoadModule(string path)
    {
        if (!Code().IsMatch(path))
        {
            return null;
        }

        var source = File.ReadAllText(path);
        var (file, folder) = (JsonSerializer.Serialize(Name(path)), JsonSerializer.Serialize(Name(Path.GetDirectoryName(path)!)));
        var start = string.Concat(new[] { (Name: "__filename", Value: file), (Name: "__dirname", Value: folder) }
            .Where(n => source.Contains(n.Name, StringComparison.Ordinal) && !Regex.IsMatch(source, $@"\b(?:const|let|var)\s+{n.Name}\b"))
            .Select(n => $"var {n.Name} = {n.Value}; "));
        var changed = Meta().Replace(source, m => m.Groups[1].Value switch { "url" => JsonSerializer.Serialize(new Uri(path).AbsoluteUri), "filename" => file, _ => folder });
        // The bundler takes care of the names that it can read. The rest of a name such as `./parts/${name}` is known when the script runs.
        if (Require().IsMatch(source))
        {
            start += $"var __pagesideRequireHere = __pagesideRequireFrom({file}); ";
            changed = Require().Replace(changed, "__pagesideRequireHere(");
        }

        return start == "" && ReferenceEquals(changed, source) ? null : start + changed;
    }

    private void Answer(string name, Func<string[], string> answer) => _engine.SetFunction(name, 1, a =>
    {
        try
        {
            return answer([Runtime.ToStr(a[0]), Runtime.ToStr(a[1]), Runtime.ToStr(a[2])]);
        }
        catch (ClientBuildException e)
        {
            _error = e;
            throw;
        }
    });

    /// <summary>Whether the scripts can read a file.</summary>
    public static bool CanRead(string file)
    {
        // Without .. in it
        var path = Path.GetFullPath(file);
        return IsInPackage(path) || s_kinds.Contains(Path.GetExtension(path)) || s_settings.Contains(Path.GetFileName(path));
    }

    private string WhyNot(string file) =>
        $"'{Name(Path.GetRelativePath(_root, file))}' can't be read by PostCSS and its plugins. Of the app's own files, they only get CSS, scripts, HTML, images and fonts. "
        + "If a plugin needs it, import it in postcss.config.mjs.";

    public static bool IsInPackage(string file) => file.Replace('\\', '/').Contains("/node_modules/", StringComparison.Ordinal);

    /// <summary>A path as the scripts have it.</summary>
    public static string Name(string path) => path.Replace('\\', '/');

    private static string ToText(byte[] bytes, string encoding) => encoding switch
    {
        "base64" => Convert.ToBase64String(bytes),
        "hex" => Convert.ToHexStringLower(bytes),
        "latin1" => Encoding.Latin1.GetString(bytes),
        _ => Encoding.UTF8.GetString(bytes),
    };

    [GeneratedRegex(@"\.[cm]?[jt]s$")]
    private static partial Regex Code();

    [GeneratedRegex(@"\bimport\.meta\.(url|filename|dirname)\b")]
    private static partial Regex Meta();

    [GeneratedRegex(@"(?<![\w$.])require\((?=`\.{1,2}/[^`]*\$\{|(['""])\.{1,2}/[^'""]*\1\s*\+)")]
    private static partial Regex Require();

    [GeneratedRegex(@"[^\w.-]+")]
    private static partial Regex NotInNames();
}
