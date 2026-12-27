using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>
/// Builds the pages of an app twice: split into files for browsers, and as one file for V8 on the server. The npm packages in
/// package.json are installed first.
/// </summary>
/// <param name="root">The folder of the app, with package.json and Pages.</param>
/// <param name="isDevelopment">Whether the build is for the one who writes the pages.</param>
internal sealed partial class ClientBuilder(string root, bool isDevelopment) : IDisposable
{
    private const string NodeModules = "node_modules/";

    /// <summary>A module with all npm packages that the pages use, so that they are in files of their own. Only during development.</summary>
    private const string PackagesEntry = "packages";

    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    /// <summary>What the browsers from the last two and a half years understand.</summary>
    private const string Target = "--target=es2022,chrome111,edge111,firefox114,safari16.4";

    private static readonly string[] s_files = ["avif", "gif", "ico", "jpeg", "jpg", "mp3", "mp4", "otf", "png", "svg", "ttf", "webm", "webp", "woff", "woff2"];

    /// <summary>Where esbuild says that *.module.css files are, and which files they are.</summary>
    private const string Styles = "pageside-css";

    /// <summary>Where esbuild says that files are when they are imported with ?raw, ?url or ?inline.</summary>
    private const string Queries = "pageside-";

    /// <summary>The files that esbuild has other names for.</summary>
    private readonly ConcurrentDictionary<string, string> _inputs = new();

    /// <summary>The folders that import.meta.glob looks in.</summary>
    private readonly ConcurrentDictionary<string, bool> _globs = new();

    private Tools? _tools;
    private Esbuild? _esbuild;
    private Compiler? _compiler;
    private StyleSheets? _styles;
    private (DateTime, DateTime) _installed;
    private (string[] Packages, string[] Own) _modules = ([], []);

    /// <summary>The app's own folders that the last build read from.</summary>
    public IReadOnlyCollection<string> Folders { get; private set; } = [];

    /// <exception cref="ClientBuildException">There is something wrong in the files, or a package can't be installed.</exception>
    public async Task<ClientBuild> BuildAsync()
    {
        var library = await PrepareAsync();
        var pages = Directory.EnumerateFiles(Path.Combine(_root, "Pages"), "*.tsx", SearchOption.AllDirectories)
            // A component that isn't a page can be in the same folder.
            .Where(file => DefaultExport().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(Path.Combine(_root, "Pages"), file)[..^".tsx".Length].Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToList();

        var server = BuildServerAsync(library, pages);
        Bundle browser;
        try
        {
            browser = await BuildBrowserAsync(library, pages);
        }
        catch (ClientBuildException) when (_modules.Own.Length > 0)
        {
            // It can be in a file that no page uses any longer.
            _modules = ([], []);
            browser = await BuildBrowserAsync(library, pages);
        }

        if (isDevelopment && Modules(browser.About, pages) is var modules && !(modules.Packages.SequenceEqual(_modules.Packages) && modules.Own.SequenceEqual(_modules.Own)))
        {
            // Each file becomes a file of its own for the browser. Then only the ones that have changed run again when a page is
            // saved, and there is never more than one React or Solid.
            _modules = modules;
            browser = await BuildBrowserAsync(library, pages);
        }

        var (script, map) = await server;
        Folders = [.. browser.About["inputs"]!.AsObject().Select(i => i.Key).Where(IsOwn).Select(i => _inputs.GetValueOrDefault(i, i)).Concat(_styles!.Files)
            .Select(f => Path.GetDirectoryName(Path.Combine(_root, f))!).Concat(_globs.Keys).Where(f => IsOwn($"{f}/".Replace('\\', '/')) && Directory.Exists(f)).Distinct()];
        return new(browser.Files, script, pages.ToDictionary(p => p, p => FilesOf(p, browser.About))) { ServerMap = map };
    }

    /// <summary>Installs what is needed.</summary>
    /// <returns>The library that the pages are written with.</returns>
    private async Task<string> PrepareAsync()
    {
        var package = Path.Combine(_root, "package.json");
        var versions = (File.GetLastWriteTimeUtc(package), File.GetLastWriteTimeUtc(Path.Combine(_root, "package-lock.json")));
        if (versions != _installed)
        {
            // Browsers get what is in the lock file, so a published app has to have been tried with the same.
            await new PackageInstaller(_root).InstallAsync(isLocked: !isDevelopment);
            _installed = (versions.Item1, File.GetLastWriteTimeUtc(Path.Combine(_root, "package-lock.json")));
        }

        foreach (var name in Resources.Names("packages"))
        {
            Files.Update(Path.Combine(_root, "node_modules", "@pageside", name["packages/".Length..]), Resources.Read(name));
        }

        var dependencies = JsonNode.Parse(File.ReadAllText(package))!["dependencies"] as JsonObject ?? [];
        var library = dependencies.ContainsKey("solid-js") ? "solid" : dependencies.ContainsKey("react-dom") ? "react"
            : throw new ClientBuildException("package.json has neither react-dom nor solid-js under dependencies, so Pageside doesn't know what the pages are written with.");

        _tools ??= await Tools.GetAsync();
        _esbuild ??= new(_tools.Esbuild, Tools.EsbuildVersion);
        _styles ??= new(_root, _esbuild);
        _styles.Clear();
        _globs.Clear();
        if (library == "solid" || isDevelopment)
        {
            _compiler ??= new(_tools, _esbuild);
            await _compiler.StartAsync();
        }

        return library;
    }

    private async Task<Bundle> BuildBrowserAsync(string library, List<string> pages)
    {
        var entries = pages.Select(page => (Name: page.Replace('/', '.'), Path: WriteEntry(page, $$"""
            import { hydrate } from '@pageside/client/{{library}}/{{(isDevelopment ? "development" : "browser")}}.ts'
            import * as page from '{{PathOf(page)}}'
            hydrate(page.default)
            """))).ToList();
        if (_modules.Packages.Length > 0)
        {
            entries.Add((PackagesEntry, WriteEntry($".{PackagesEntry}", string.Concat(_modules.Packages.Select((path, i) => $"export * as p{i} from '{path}'\n")))));
        }

        entries.AddRange(_modules.Own.Select(m => (m.Replace("../", "").Replace('/', '.'), $"./{m}")));

        var bundle = await _esbuild!.BuildAsync(
            _root, entries,
            [
                .. Flags(isServer: false), Target, "--platform=browser", $"--conditions={Conditions}", "--format=esm", "--splitting", "--entry-names=[name]-[hash]", "--chunk-names=shared-[hash]",
                // The names of classes in *.module.css would not be the same as on the server if they were made shorter here.
                .. isDevelopment ? ["--sourcemap=linked"] : (string[])["--minify-syntax", "--minify-whitespace"],
                .. isDevelopment && library == "react" ? [$"--alias:react-refresh/runtime={_tools!.Folder.Replace('\\', '/')}/node_modules/react-refresh/runtime.js"] : (string[])[],
                .. isDevelopment && library == "solid" ? ["--alias:solid-refresh=@pageside/client/solid/refresh.ts"] : (string[])[],
            ],
            Hooks(library, isServer: false));
        if (!isDevelopment)
        {
            await Parallel.ForEachAsync(bundle.Files.Keys.Where(f => f.EndsWith(".js", StringComparison.Ordinal)).ToList(), async (file, _) =>
            {
                var content = await _esbuild.TransformAsync(bundle.Files[file], "--minify", "--format=esm", Target);
                lock (bundle)
                {
                    bundle.Files[file] = content;
                }
            });
        }

        return bundle;
    }

    private async Task<(string Script, byte[]? Map)> BuildServerAsync(string library, List<string> pages)
    {
        var entry = WriteEntry(".server", $$"""
            import { serve } from '@pageside/client/{{library}}/server.ts'
            {{string.Concat(pages.Select((page, i) => $"import * as p{i} from '{PathOf(page)}'\n"))}}
            serve({ {{string.Join(", ", pages.Select((page, i) => $"'{page}': p{i}"))}} })
            """);
        var bundle = await _esbuild!.BuildAsync(
            _root, [("server", entry)],
            [
                .. Flags(isServer: true), "--target=esnext", "--platform=neutral", "--format=iife", "--main-fields=module,main",
                $"--conditions=worker,{Conditions}",
                .. isDevelopment ? ["--sourcemap=external"] : (string[])[],
                .. isDevelopment && library == "solid" ? ["--alias:solid-refresh=@pageside/client/solid/refresh-server.ts"] : (string[])[],
            ],
            Hooks(library, isServer: true));
        return (Encoding.UTF8.GetString(bundle.Files["server.js"]), bundle.Files.GetValueOrDefault("server.js.map"));
    }

    /// <summary>Which files to choose from the packages. Libraries for Solid have JSX that hasn't been translated.</summary>
    private string Conditions => $"solid,module,{(isDevelopment ? "development" : "production")}";

    private IEnumerable<string> Flags(bool isServer) =>
    [
        "--jsx=automatic",
        .. isDevelopment ? ["--jsx-dev"] : (string[])[],
        $"--define:process.env.NODE_ENV=\"{(isDevelopment ? "development" : "production")}\"",
        .. ViteImports.EnvironmentFlags(_root, isDevelopment, isServer),
        $"--public-path={ClientBuild.RequestPath}",
        "--asset-names=[name]-[hash]",
        .. s_files.Select(f => $"--loader:.{f}=file"),
    ];

    private string PathOf(string page) => $"{_root.Replace('\\', '/')}/Pages/{page}.tsx";

    /// <summary>Where a module is that only the build needs.</summary>
    private string EntryOf(string name) => $"{NodeModules}.pageside/{(isDevelopment ? "development" : "production")}/{name}.js";

    private string WriteEntry(string name, string content)
    {
        Files.Update(Path.Combine(_root, EntryOf(name)), content);
        return $"./{EntryOf(name)}";
    }

    private List<Hook> Hooks(string library, bool isServer)
    {
        return
        [
            // Two pages often have a file with the same name, such as Index.module.css. esbuild would call the classes in the
            // second one something else, and not the same in the browser as on the server. So the whole path is used as the name.
            new("on-resolve", @"\.module\.(css|scss|sass)$", "", async request =>
            {
                if (await _esbuild!.ResolveAsync(request) is not { } path)
                {
                    return [];
                }

                var name = Path.GetRelativePath(_root, path).Replace('\\', '/').Replace('/', '_');
                _inputs[$"{Styles}:{name}"] = path;
                return Esbuild.Map(("path", name), ("namespace", Styles));
            }),
            new("on-load", ".*", Styles, request => ReadStylesAsync(_inputs[$"{Styles}:{request["path"]}"], "local-css")),
            new("on-load", @"\.(css|scss|sass)$", "file", request => ReadStylesAsync((string)request["path"]!, "css")),

            // An address such as url(/logo.svg) is for the browser. The file is in wwwroot.
            new("on-resolve", "^/", "", request => Task.FromResult(request["kind"] is "url-token" ? Esbuild.Map(("path", request["path"]), ("external", true)) : [])),

            // ./logo.svg?raw is what is in the file, ?url is where it is, and ?inline is the file as an address of its own.
            new("on-resolve", @"\?(raw|url|inline)$", "", async request =>
            {
                var import = (string)request["path"]!;
                var query = import.LastIndexOf('?');
                if (await _esbuild!.ResolveAsync(request, import[..query]) is not { } path)
                {
                    return [];
                }

                var kind = $"{Queries}{import[(query + 1)..]}";
                _inputs[$"{kind}:{path}"] = path;
                return Esbuild.Map(("path", path), ("namespace", kind));
            }),
            new("on-load", ".*", $"{Queries}raw", request => ReadAsync((string)request["path"]!, "text")),
            new("on-load", ".*", $"{Queries}url", request => ReadAsync((string)request["path"]!, "file")),
            new("on-load", ".*", $"{Queries}inline", request => (string)request["path"]! is var path && Path.GetExtension(path) is ".css" or ".scss" or ".sass"
                ? ReadStylesAsync(path, "text")
                : ReadAsync(path, "dataurl")),

            new("on-load", @"\.[cm]?[jt]sx?$", "file", request => ReadCodeAsync((string)request["path"]!, library, isServer)),
        ];
    }

    private static async Task<Dictionary<string, object?>> ReadAsync(string path, string loader) =>
        Esbuild.Map(("contents", await File.ReadAllBytesAsync(path)), ("loader", loader), ("resolveDir", Path.GetDirectoryName(path)));

    private async Task<Dictionary<string, object?>> ReadStylesAsync(string path, string loader)
    {
        try
        {
            var sheet = await _styles!.GetAsync(path);
            var css = isDevelopment && sheet.Map is not null && loader != "text" ? $"{sheet.Css}\n/*# sourceMappingURL={DataUrl(sheet.Map)} */" : sheet.Css;
            return Esbuild.Map(("contents", Encoding.UTF8.GetBytes(css)), ("loader", loader), ("resolveDir", Path.GetDirectoryName(path)));
        }
        catch (SourceException e)
        {
            var line = (await File.ReadAllLinesAsync(e.File)).ElementAtOrDefault(e.Line - 1) ?? "";
            return Esbuild.Error(e.Message, NameOf(e.File), e.Line, e.Column, line);
        }
    }

    private async Task<Dictionary<string, object?>> ReadCodeAsync(string path, string library, bool isServer)
    {
        var isOwn = IsOwn(path.Replace('\\', '/'));
        // Libraries for Solid have JSX in them too.
        var kind = library == "solid" ? (path.EndsWith('x') ? $"solid-{(isOwn && isDevelopment ? "refresh-" : "")}{(isServer ? "server" : "browser")}" : null)
            : isOwn && isDevelopment && !isServer ? "react-refresh" : null;
        if (!isOwn && kind is null)
        {
            return [];
        }

        var file = await File.ReadAllTextAsync(path);
        var source = isOwn ? ViteImports.ExpandGlobs(file, path, _root, folder => _globs[folder] = true) : file;
        var loader = path.EndsWith("ts", StringComparison.Ordinal) ? "ts" : "tsx";
        return kind is not null ? await CompileAsync(path, source, kind, library == "solid" ? "ts" : loader)
            : source == file ? []
            : Esbuild.Map(("contents", Encoding.UTF8.GetBytes(source)), ("loader", loader), ("resolveDir", Path.GetDirectoryName(path)));
    }

    private async Task<Dictionary<string, object?>> CompileAsync(string path, string source, string kind, string loader)
    {
        var name = NameOf(path);
        var result = await _compiler!.CompileAsync(path, name, source, kind);
        if (result.Error is not null)
        {
            return Esbuild.Error(result.Error, name, result.Line, result.Column, source.Split('\n')[result.Line - 1].TrimEnd('\r'));
        }

        // The functions are there from the start, no matter where in the file they are.
        var code = kind != "react-refresh" ? result.Code! : $$"""
            {{result.Code}}
            import { register as $register$, sign as $sign$ } from '@pageside/client/react/refresh.ts'
            function $RefreshReg$(type, id) { $register$(type, '{{name}} ' + id) }
            function $RefreshSig$() { return $sign$() }
            """;
        if (isDevelopment)
        {
            code += $"\n//# sourceMappingURL={DataUrl(result.Map!)}";
        }

        return Esbuild.Map(
            ("contents", Encoding.UTF8.GetBytes(code)),
            ("loader", loader),
            ("resolveDir", Path.GetDirectoryName(path)));
    }

    private static string DataUrl(string map) => $"data:application/json;base64,{Convert.ToBase64String(Encoding.UTF8.GetBytes(map))}";

    private string NameOf(string path) => Path.GetRelativePath(_root, path).Replace('\\', '/');

    /// <summary>Whether a file is the app's and not from an npm package.</summary>
    private static bool IsOwn(string input) => !input.Contains(NodeModules, StringComparison.Ordinal);

    /// <summary>The modules that the pages use: those from npm packages that the app's own files import, and the app's own.</summary>
    private (string[] Packages, string[] Own) Modules(JsonObject about, List<string> pages)
    {
        var inputs = about["inputs"]!.AsObject();
        var found = new HashSet<string>();
        void Follow(string input)
        {
            // What a package imports comes with it.
            if (!found.Add(input) || !IsOwn(input) && !input.StartsWith($"{NodeModules}.pageside/", StringComparison.Ordinal))
            {
                return;
            }

            foreach (var import in inputs[input]!["imports"]!.AsArray().Where(i => i!["external"] is null))
            {
                Follow((string)import!["path"]!);
            }
        }

        foreach (var page in pages)
        {
            Follow(EntryOf(page));
        }

        var code = found.Where(i => Code().IsMatch(i) && !_inputs.ContainsKey(i)).ToLookup(IsOwn);
        return (
            [
                .. code[false].Where(i => !i.StartsWith($"{NodeModules}.pageside/", StringComparison.Ordinal))
                    .Select(path => Path.GetFullPath(Path.Combine(_root, path)).Replace('\\', '/')).Order(StringComparer.Ordinal),
            ],
            [.. code[true].Order(StringComparer.Ordinal)]);
    }

    private PageFiles FilesOf(string page, JsonObject about)
    {
        var outputs = about["outputs"]!.AsObject();
        var script = outputs.First(o => (string?)o.Value!["entryPoint"] == EntryOf(page));
        var imports = new List<string>();
        void Collect(JsonNode output)
        {
            foreach (var import in output["imports"]!.AsArray().Where(i => (string)i!["kind"]! == "import-statement" && i["external"] is null))
            {
                var file = (string)import!["path"]!;
                if (!imports.Contains(file))
                {
                    imports.Add(file);
                    Collect(outputs[file]!);
                }
            }
        }

        Collect(script.Value!);
        return new(script.Key, imports, script.Value!["cssBundle"] is { } css ? [(string)css!] : []);
    }

    public void Dispose()
    {
        _compiler?.Dispose();
        _styles?.Dispose();
        _esbuild?.Dispose();
    }

    [GeneratedRegex(@"\.[cm]?[jt]sx?$")]
    private static partial Regex Code();

    [GeneratedRegex(@"\bexport\s+default\b|\bas\s+default\b")]
    private static partial Regex DefaultExport();
}
