using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pageside.Compiler;

namespace Pageside.Build;

/// <summary>
/// Builds the pages of an app twice: split into files for browsers, and as one file for the server. The npm packages in
/// package.json are installed first.
/// </summary>
/// <param name="root">The folder of the app, with package.json and Pages.</param>
/// <param name="isDevelopment">Whether the build is for the one who writes the pages.</param>
internal sealed partial class ClientBuilder(string root, bool isDevelopment) : IDisposable
{
    private const string NodeModules = "node_modules/";

    /// <summary>
    /// Is after the path to a file that starts with 'use client', when the server needs the file itself. Without it, the server gets
    /// what makes islands of its components.
    /// </summary>
    private const string ClientMark = "?client";

    /// <summary>A module with all npm packages that the pages use, so that they are in files of their own. Only during development.</summary>
    private const string PackagesEntry = "packages";

    private readonly string _root = Files.WithoutLinks(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));

    /// <summary>What the browsers from the last two and a half years understand.</summary>
    private const string Target = "--target=es2022,chrome111,edge111,firefox114,safari16.4";

    private static readonly string[] s_files = ["avif", "gif", "ico", "jpeg", "jpg", "mp3", "mp4", "otf", "png", "svg", "ttf", "webm", "webp", "woff", "woff2"];

    /// <summary>Where esbuild says that *.module.css files are, and which files they are.</summary>
    private const string Styles = "pageside-css";

    private readonly ConcurrentDictionary<string, string> _styles = new();

    /// <summary>What was in the app's own files just before the server's build read them.</summary>
    private readonly ConcurrentDictionary<string, byte[]> _hashes = new();

    /// <summary>The library for the server, and which packages were installed when it was built.</summary>
    private (ServerScript Script, (DateTime, DateTime) Installed)? _library;

    /// <summary>Whether Preact is there in place of React.</summary>
    private bool _isPreact;

    private Tools? _tools;
    private Esbuild? _esbuild;
    private (DateTime, DateTime) _installed;
    private (string[] Packages, string[] Own) _modules = ([], []);

    /// <summary>The app's own folders that the last build read from.</summary>
    public IReadOnlyCollection<string> Folders { get; private set; } = [];

    /// <exception cref="ClientBuildException">There is something wrong in the files, or a package can't be installed.</exception>
    public async Task<ClientBuild> BuildAsync()
    {
        await PrepareAsync();
        var pages = Directory.EnumerateFiles(Path.Combine(_root, "Pages"), "*.tsx", SearchOption.AllDirectories)
            // A component that isn't a page can be in the same folder.
            .Where(file => DefaultExport().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(Path.Combine(_root, "Pages"), file)[..^".tsx".Length].Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToLookup(page => IsClient(PathOf(page)));

        // It tells which files the pages use, and which of those that run in the browser.
        var (server, inputs) = await BuildServerAsync([.. pages[false]], [.. pages[true]]);
        Folders = [.. inputs.Select(i => _styles.GetValueOrDefault(i.Key, WithoutMark(i.Key))).Where(IsOwn).Select(i => Path.GetDirectoryName(Path.Combine(_root, i))!).Distinct()];
        var onServer = pages[false].ToDictionary(page => page, page => FilesOnServer(page, inputs));
        await CheckAsync([.. onServer.Values.SelectMany(f => f.Own).Distinct()]);

        var islands = onServer.Values.SelectMany(f => f.Islands).Distinct().Order(StringComparer.Ordinal).ToList();
        var styles = BuildStylesAsync([.. pages[false].Select(page => (page, onServer[page].Islands.Count > 0))]);
        var scripts = await BuildScriptsAsync([.. pages[true]], islands);
        var (files, about) = await styles;
        var clientPages = pages[true].ToDictionary(page => page, page => new PageFiles(ScriptOf(page, scripts.About), StylesOf(page, scripts.About)));
        var staticPages = pages[false].ToDictionary(page => page, page => new PageFiles(null, StylesOf(page, about))
        {
            Version = isDevelopment ? VersionOf(onServer[page].Own) : null,
        });
        foreach (var (name, content) in scripts.Files)
        {
            files[name] = content;
        }

        return new(files, server, new(
            clientPages.Concat(staticPages).OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(),
            islands.ToDictionary(NameOf, island => ScriptOf(EntryOfIsland(island), scripts.About))));
    }

    /// <summary>Whether a file starts with 'use client', so that what it exports runs in the browser too.</summary>
    private static bool IsClient(string path) => UseClient().IsMatch(File.ReadAllText(path));

    /// <summary>What a page that only the server has uses: the app's own files, and those with islands.</summary>
    private static (IReadOnlyCollection<string> Own, IReadOnlyCollection<string> Islands) FilesOnServer(string page, JsonObject inputs)
    {
        var (own, islands) = (new HashSet<string>(), new HashSet<string>());
        void Follow(string input)
        {
            if (inputs[input]!["imports"]!.AsArray().Any(i => (string)i!["path"]! == input + ClientMark))
            {
                islands.Add(input);
            }
            else if (IsOwn(input) && own.Add(input))
            {
                foreach (var import in inputs[input]!["imports"]!.AsArray().Where(i => i!["external"] is null))
                {
                    Follow((string)import!["path"]!);
                }
            }
        }

        Follow($"Pages/{page}.tsx");
        return (own, islands);
    }

    /// <summary>Stops the build when something in the files would do nothing, since it needs the browser.</summary>
    private async Task CheckAsync(IReadOnlyCollection<string> files)
    {
        var errors = new List<Dictionary<string, object?>>();
        foreach (var file in files.Where(f => Code().IsMatch(f)))
        {
            var path = Path.Combine(_root, file);
            var source = await File.ReadAllTextAsync(path);
            try
            {
                errors.AddRange(FindDead(Contents.Of(source, path)).Select(dead => ErrorIn(
                    file, source, dead.Line, dead.Column,
                    $"'{dead.Name}' does nothing here, since this file only runs on the server. Write 'use client' at the top of the file, or move the "
                    + "component to a file of its own that starts with it.")));
            }
            catch (SyntaxException e)
            {
                errors.Add(ErrorIn(file, source, e.Line, e.Column, e.Message));
            }
        }

        if (errors.Count > 0)
        {
            await _esbuild!.ThrowAsync(errors);
        }
    }

    /// <summary>What only does something in the browser, such as onClick.</summary>
    private static IEnumerable<Place> FindDead(Contents contents) =>
        contents.Uses.Where(u => OnlyInBrowser(u.Module, u.Name)).Select(u => new Place(u.Name, u.Line, u.Column)).Concat(contents.Handlers)
            .OrderBy(p => p.Line).ThenBy(p => p.Column);

    private static bool OnlyInBrowser(string module, string name) => module switch
    {
        "react" or "preact/hooks" or "preact/compat" => name is "useState" or "useReducer" or "useEffect" or "useLayoutEffect" or "useInsertionEffect"
            or "useEffectEvent" or "useImperativeHandle" or "useTransition" or "useOptimistic" or "useActionState",
        "@preact/signals" => name is "useSignal" or "useSignalEffect",
        _ => module.StartsWith("@pageside/headless/", StringComparison.Ordinal),
    };

    /// <param name="line">Where it is, from 1.</param>
    /// <param name="column">Where it is on the line, from 1.</param>
    private static Dictionary<string, object?> ErrorIn(string file, string source, int line, int column, string text) =>
        Esbuild.Error(text, file, line, column - 1, source.Split('\n')[line - 1].TrimEnd('\r'));

    /// <summary>
    /// Is another one when a page that only the server has has changed. A file that is saved during the build may give the old
    /// version to the new page, but never the other way around: then an open page would not be loaded again after the next build.
    /// </summary>
    private string VersionOf(IEnumerable<string> files) => Convert.ToHexStringLower(SHA256.HashData(
        [
            .. BitConverter.GetBytes(_installed.Item2.Ticks),
            // CSS is replaced in the open page. What is written right in an import, as a data: address, has no file.
            .. files.Where(f => !f.EndsWith(".css", StringComparison.Ordinal)).Order(StringComparer.Ordinal).SelectMany(f => _hashes.GetValueOrDefault(f) ?? []),
        ]))[..10];

    /// <summary>Installs what is needed.</summary>
    private async Task PrepareAsync()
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
        _isPreact = dependencies.ContainsKey("preact");
        var needed = _isPreact ? "preact-render-to-string" : "react-dom";
        if (!dependencies.ContainsKey(needed))
        {
            throw new ClientBuildException($"package.json doesn't have {needed} under dependencies. Pages in .tsx files are written with React or Preact.");
        }

        _tools ??= await Tools.GetAsync();
        if (_esbuild is null or { HasStopped: true })
        {
            // Such as when the computer ran out of memory.
            _esbuild?.Dispose();
            _esbuild = new(_tools.Esbuild, Tools.EsbuildVersion);
        }
    }

    /// <summary>Builds what the browser takes over: whole pages, and the files with islands.</summary>
    private async Task<Bundle> BuildScriptsAsync(List<string> pages, List<string> islands)
    {
        if (pages.Count + islands.Count == 0)
        {
            return new([], []);
        }

        var client = $"{Client}/{(isDevelopment ? "development" : "browser")}.ts";
        List<(string Name, string Path)> entries =
        [
            .. pages.Select(page => (page.Replace('/', '.'), WriteEntry(page, $$"""
                import { hydrate } from '{{client}}'
                import * as page from '{{PathOf(page)}}'
                hydrate(page.default)
                """))),
            .. islands.Select(island => ($"{NameOf(island)}.island", WriteEntry(EntryOfIsland(island), $$"""
                import { hydrateIslands } from '{{client}}'
                import * as components from '{{_root.Replace('\\', '/')}}/{{island}}'
                hydrateIslands('{{NameOf(island)}}', components)
                """))),
        ];
        var all = pages.Concat(islands.Select(EntryOfIsland)).ToList();
        Bundle bundle;
        try
        {
            bundle = await BuildScriptsAsync(entries);
        }
        catch (ClientBuildException) when (_modules.Own.Length > 0)
        {
            // It can be in a file that no page uses any longer.
            _modules = ([], []);
            bundle = await BuildScriptsAsync(entries);
        }

        if (isDevelopment && Modules(bundle.About, all) is var modules && !(modules.Packages.SequenceEqual(_modules.Packages) && modules.Own.SequenceEqual(_modules.Own)))
        {
            // Each file becomes a file of its own for the browser. Then only the ones that have changed run again when a page is
            // saved, and there is never more than one copy of the library.
            _modules = modules;
            bundle = await BuildScriptsAsync(entries);
        }

        // The page around an island has its CSS.
        foreach (var style in islands.SelectMany(island => StylesOf(EntryOfIsland(island), bundle.About)))
        {
            bundle.Files.Remove(style);
            bundle.Files.Remove($"{style}.map");
        }

        return bundle;
    }

    private async Task<Bundle> BuildScriptsAsync(IEnumerable<(string Name, string Path)> pages)
    {
        var entries = pages.ToList();
        if (_modules.Packages.Length > 0)
        {
            entries.Add((PackagesEntry, WriteEntry($".{PackagesEntry}", string.Concat(_modules.Packages.Select((path, i) => $"export * as p{i} from '{path}'\n")))));
        }

        entries.AddRange(_modules.Own.Select(m => (m.Replace("../", "").Replace('/', '.'), $"./{m}")));

        var bundle = await BuildBrowserAsync(entries);
        if (!isDevelopment)
        {
            await Parallel.ForEachAsync(bundle.Files.Keys.Where(f => f.EndsWith(".js", StringComparison.Ordinal)).ToList(), async (file, _) =>
            {
                var content = await _esbuild!.TransformAsync(bundle.Files[file], "--minify", "--format=esm", Target);
                lock (bundle)
                {
                    bundle.Files[file] = content;
                }
            });
        }

        return bundle;
    }

    /// <summary>Builds the CSS of pages that only the server has, and the images and such that are in them.</summary>
    private async Task<Bundle> BuildStylesAsync(List<(string Name, bool HasIslands)> pages)
    {
        if (pages.Count == 0)
        {
            return new([], []);
        }

        var bundle = await BuildBrowserAsync(pages.Select(page => (page.Name.Replace('/', '.'), WriteEntry(page.Name,
            // It comes first, so that the page can have another rule.
            $"{(page.HasIslands ? "import '@pageside/client/island.css'\n" : "")}import '{PathOf(page.Name)}'"))));
        // The JavaScript is only there to find them.
        foreach (var file in bundle.About["outputs"]!.AsObject().Where(o => o.Key.EndsWith(".js", StringComparison.Ordinal)))
        {
            bundle.Files.Remove(file.Key);
            bundle.Files.Remove($"{file.Key}.map");
        }

        return bundle;
    }

    private Task<Bundle> BuildBrowserAsync(IEnumerable<(string Name, string Path)> entries) => _esbuild!.BuildAsync(
        _root, entries,
        [
            .. Flags(), Target, "--platform=browser", $"--conditions={Conditions}", "--format=esm", "--splitting", "--entry-names=[name]-[hash]", "--chunk-names=shared-[hash]",
            // The names of classes in *.module.css would not be the same as on the server if they were made shorter here.
            .. isDevelopment ? ["--sourcemap=linked"] : (string[])["--minify-syntax", "--minify-whitespace"],
            .. isDevelopment ? [$"--alias:react-refresh/runtime={Tool("react-refresh/runtime.js")}", $"--alias:@prefresh/core={Tool("@prefresh/core/src/index.js")}"] : (string[])[],
        ],
        Hooks(isServer: false));

    /// <summary>A file in one of the packages that Pageside builds with.</summary>
    private string Tool(string file) => $"{_tools!.Folder.Replace('\\', '/')}/node_modules/{file}";

    private async Task<(IReadOnlyList<ServerScript> Scripts, JsonObject Inputs)> BuildServerAsync(List<string> pages, List<string> clientPages)
    {
        var entry = WriteEntry(".server", $$"""
            import { serve } from '{{Client}}/server.ts'
            {{string.Concat(pages.Select((page, i) => $"import * as p{i} from '{PathOf(page)}'\n"))}}
            {{string.Concat(clientPages.Select((page, i) => $"import * as c{i} from '{PathOf(page)}{ClientMark}'\n"))}}
            serve(
              { {{string.Join(", ", pages.Select((page, i) => $"'{page}': p{i}"))}} },
              { {{string.Join(", ", clientPages.Select((page, i) => $"'{page}': c{i}"))}} },
            )
            """);
        if (!isDevelopment)
        {
            var (all, _, about) = await BuildScriptAsync("server", entry, Hooks(isServer: true));
            return ([new("server.js", all)], about);
        }

        var library = BuildLibraryAsync();
        var (source, map, inputs) = await BuildScriptAsync("server", entry,
        [
            // The path has node_modules in it, since the module isn't one of the app's own files.
            new("on-resolve", LibraryImport, "", request => Task.FromResult(InLibrary((string)request["path"]!) is var name && LibraryModules.Contains(name)
                ? Esbuild.Map(("path", $"{NodeModules}{name}"), ("namespace", Library)) : [])),
            new("on-load", ".*", Library, request =>
                Task.FromResult(Esbuild.Map(("contents", Encoding.UTF8.GetBytes($"module.exports = {LibraryVariable}['{((string)request["path"]!)[NodeModules.Length..]}']")), ("loader", "js")))),
            .. Hooks(isServer: true),
        ]);
        return ([await library, new("server.js", source) { Map = map }], inputs);
    }

    /// <summary>Builds one script for the server.</summary>
    private async Task<(string Source, byte[]? Map, JsonObject Inputs)> BuildScriptAsync(string name, string entry, IReadOnlyList<Hook> hooks)
    {
        var bundle = await _esbuild!.BuildAsync(
            _root, [(name, entry)],
            [
                .. Flags(), "--target=esnext", "--platform=neutral", "--format=iife", "--main-fields=module,main",
                $"--conditions=worker,{Conditions}",
                .. isDevelopment ? ["--sourcemap=external"] : (string[])[],
            ],
            hooks);
        return (Encoding.UTF8.GetString(bundle.Files[$"{name}.js"]), bundle.Files.GetValueOrDefault($"{name}.js.map"), bundle.About["inputs"]!.AsObject());
    }

    /// <summary>
    /// Builds React or Preact on its own, once for each time that packages are installed. It is most of what the server runs, and it
    /// would take longer to show a page that was saved if .NET code had to be made of it again. The code is kept until the next time that
    /// the app starts too.
    /// </summary>
    private async Task<ServerScript> BuildLibraryAsync()
    {
        if (_library is { } known && known.Installed == _installed)
        {
            return known.Script;
        }

        var entry = WriteEntry(".library", $$"""
            import '@pageside/client/engine.ts'
            {{LibraryVariable}} = { {{string.Join(", ", LibraryModules.Select(m => $"'{m}': require('{m}')"))}} }
            """);
        var (source, map, _) = await BuildScriptAsync("library", entry, Hooks(isServer: true));
        var script = new ServerScript("library.js", source, GetCode) { Map = map };
        // It takes about as long as the rest of the build.
        _ = Task.Run(() => script.Code);
        _library = (script, _installed);
        return script;

        byte[] GetCode()
        {
            var folder = Path.GetDirectoryName(Path.Combine(_root, EntryOf(".library")))!;
            var file = Path.Combine(folder, $"library.{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ServerScript.EngineId + source)))[..16]}.bin");
            if (File.Exists(file))
            {
                return File.ReadAllBytes(file);
            }

            var code = ServerScript.Compile("library.js", source);
            foreach (var old in Directory.GetFiles(folder, "library.*.bin"))
            {
                File.Delete(old);
            }

            Files.Write(file, code);
            return code;
        }
    }

    /// <summary>What esbuild calls the modules that the server has in a script of their own during development.</summary>
    private const string Library = "pageside-library";

    private const string LibraryVariable = "globalThis.__pagesideLibrary";

    private const string LibraryImport = "^(react|react-dom|preact|preact-render-to-string)(/.*)?$";

    private string[] LibraryModules => _isPreact
        ? ["preact", "preact/compat", "preact/hooks", "preact/jsx-dev-runtime", "preact/jsx-runtime", "preact-render-to-string"]
        : ["react", "react/jsx-dev-runtime", "react/jsx-runtime", "react-dom", "react-dom/server.browser"];

    /// <summary>What an import becomes when Preact is there in place of React. It is for packages from npm too.</summary>
    private string InLibrary(string name) => !_isPreact || !name.StartsWith("react", StringComparison.Ordinal) ? name : name switch
    {
        "react" or "react-dom" => "preact/compat",
        // The other one needs Node.
        "react-dom/server" => "preact/compat/server.browser",
        _ => $"preact/compat{name[name.IndexOf('/')..]}",
    };

    /// <summary>Where the JavaScript is that is Pageside's own for the library.</summary>
    private string Client => $"@pageside/client/{(_isPreact ? "preact" : "react")}";

    /// <summary>Which files to choose from the packages.</summary>
    private string Conditions => $"module,{(isDevelopment ? "development" : "production")}";

    private IEnumerable<string> Flags() =>
    [
        "--jsx=automatic",
        .. isDevelopment ? ["--jsx-dev"] : (string[])[],
        $"--define:process.env.NODE_ENV=\"{(isDevelopment ? "development" : "production")}\"",
        $"--public-path={ClientBuild.RequestPath}",
        "--asset-names=[name]-[hash]",
        .. s_files.Select(f => $"--loader:.{f}=file"),
    ];

    private static string WithoutMark(string input) => input.EndsWith(ClientMark, StringComparison.Ordinal) ? input[..^ClientMark.Length] : input;

    /// <summary>What a file is called in the page, and what its script is called.</summary>
    private static string NameOf(string file)
    {
        var name = file.Replace("../", "").Replace('/', '.');
        return Code().Replace(name.StartsWith("Pages.", StringComparison.Ordinal) ? name["Pages.".Length..] : name, "");
    }

    private static string EntryOfIsland(string file) => $".islands/{NameOf(file)}";

    private string PathOf(string page) => $"{_root.Replace('\\', '/')}/Pages/{page}.tsx";

    /// <summary>Where a module is that only the build needs.</summary>
    private string EntryOf(string name) => $"{NodeModules}.pageside/{(isDevelopment ? "development" : "production")}/{name}.js";

    private string WriteEntry(string name, string content)
    {
        Files.Update(Path.Combine(_root, EntryOf(name)), content);
        return $"./{EntryOf(name)}";
    }

    private List<Hook> Hooks(bool isServer)
    {
        var hooks = new List<Hook>
        {
            // Two pages often have a file with the same name, such as Index.module.css. esbuild would call the classes in the
            // second one something else, and not the same in the browser as on the server. So the whole path is used as the name.
            new("on-resolve", @"\.module\.css$", "", async request =>
            {
                if (await _esbuild!.ResolveAsync(request) is not { } file)
                {
                    return [];
                }

                var path = Path.GetRelativePath(_root, file).Replace('\\', '/');
                var name = path.Replace('/', '_');
                _styles[$"{Styles}:{name}"] = path;
                return Esbuild.Map(("path", name), ("namespace", Styles));
            }),
            new("on-load", ".*", Styles, async request =>
            {
                var path = Path.Combine(_root, _styles[$"{Styles}:{request["path"]}"]);
                return Esbuild.Map(("contents", await File.ReadAllBytesAsync(path)), ("loader", "local-css"), ("resolveDir", Path.GetDirectoryName(path)));
            }),

            // Pageside.Headless puts it there when the app is built.
            new("on-resolve", "^@pageside/headless/", "", _ => Task.FromResult(File.Exists(Path.Combine(_root, NodeModules, "@pageside/headless/package.json")) ? []
                : Esbuild.Error("The components are in the package Pageside.Headless. Add it with: dotnet add package Pageside.Headless --prerelease"))),

            // An address such as url(/logo.svg) is for the browser. The file is in wwwroot.
            new("on-resolve", "^/", "", request => Task.FromResult(request["kind"] is "url-token" ? Esbuild.Map(("path", request["path"]), ("external", true)) : [])),
        };

        if (_isPreact)
        {
            // Everything has to use the one in the app, also what Pageside adds during development.
            hooks.Add(new("on-resolve", LibraryImport, "", async request =>
            {
                request["path"] = InLibrary((string)request["path"]!);
                request["importer"] = "";
                request["resolveDir"] = _root;
                return await _esbuild!.ResolveAsync(request) is { } file ? Esbuild.Map(("path", file)) : [];
            }));
        }

        if (isServer && isDevelopment)
        {
            hooks.Insert(0, new("on-load", ".*", "file", async request =>
            {
                var file = Path.GetRelativePath(_root, (string)request["path"]!).Replace('\\', '/');
                if (IsOwn(file))
                {
                    _hashes[file] = SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(_root, file)));
                }

                // The ones after this one get the file itself.
                return [];
            }));
        }

        if (isServer)
        {
            hooks.Add(new("on-resolve", @"\?client$", "", request => Task.FromResult(Esbuild.Map(("path", WithoutMark((string)request["path"]!)), ("namespace", "file"), ("suffix", ClientMark)))));
            // Is before the others, which get the file itself.
            hooks.Add(new("on-load", @"\.[cm]?[jt]sx?$", "file", async request =>
                (string)request["path"]! is var path && IsOwn(path.Replace('\\', '/')) && request["suffix"] is not ClientMark && IsClient(path) ? await IslandsAsync(path) : []));
        }

        if (isDevelopment && !isServer)
        {
            hooks.Add(new("on-load", @"\.[cm]?[jt]sx?$", "file", async request =>
                (string)request["path"]! is var path && IsOwn(path.Replace('\\', '/')) ? await AddRefreshAsync(path) : []));
        }

        return hooks;
    }

    /// <summary>
    /// What the server has in place of a file that starts with 'use client'. It has the same names, but each component becomes an
    /// island when a page that only the server has uses it.
    /// </summary>
    private async Task<Dictionary<string, object?>> IslandsAsync(string path)
    {
        IReadOnlyList<string> names;
        try
        {
            names = Contents.Of(await File.ReadAllTextAsync(path), path).Exports;
        }
        catch (SyntaxException)
        {
            // esbuild tells what is wrong in the file.
            return [];
        }

        var file = NameOf(Path.GetRelativePath(_root, path).Replace('\\', '/'));
        var code = $$"""
            import { island } from '{{Client}}/island.ts'
            import * as client from '{{path.Replace('\\', '/')}}{{ClientMark}}'
            {{string.Concat(names.Select((name, i) => $"const c{i} = island(client['{name}'], '{file}', '{name}')\n"))}}
            export { {{string.Join(", ", names.Select((name, i) => $"c{i} as '{name}'"))}} }
            """;
        return Esbuild.Map(("contents", Encoding.UTF8.GetBytes(code)), ("loader", "js"), ("resolveDir", Path.GetDirectoryName(path)));
    }

    /// <summary>Tells the library which components there are, so that a page keeps its state when it is saved. esbuild does the rest.</summary>
    private async Task<Dictionary<string, object?>> AddRefreshAsync(string path)
    {
        var source = await File.ReadAllTextAsync(path);
        var name = Path.GetRelativePath(_root, path).Replace('\\', '/');
        try
        {
            var result = Compiler.Compiler.AddRefresh(source, name, $"{Client}/refresh.ts");
            return Loaded(path, result.Code, result.Map, path.EndsWith("ts", StringComparison.Ordinal) ? "ts" : "tsx");
        }
        catch (SyntaxException e)
        {
            return ErrorIn(name, source, e.Line, e.Column, e.Message);
        }
    }

    private Dictionary<string, object?> Loaded(string path, string code, string map, string loader)
    {
        if (isDevelopment)
        {
            code += $"\n//# sourceMappingURL=data:application/json;base64,{Convert.ToBase64String(Encoding.UTF8.GetBytes(map))}";
        }

        return Esbuild.Map(("contents", Encoding.UTF8.GetBytes(code)), ("loader", loader), ("resolveDir", Path.GetDirectoryName(path)));
    }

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

        var code = found.Where(i => Code().IsMatch(i)).ToLookup(IsOwn);
        return (
            [
                .. code[false].Where(i => !i.StartsWith($"{NodeModules}.pageside/", StringComparison.Ordinal))
                    .Select(path => Path.GetFullPath(Path.Combine(_root, path)).Replace('\\', '/')).Order(StringComparer.Ordinal),
            ],
            [.. code[true].Order(StringComparer.Ordinal)]);
    }

    /// <summary>The script that an entry became, and what it imports.</summary>
    private ScriptFiles ScriptOf(string entry, JsonObject about)
    {
        var outputs = about["outputs"]!.AsObject();
        var script = OutputOf(entry, about);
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
        return new(script.Key, imports);
    }

    private IReadOnlyList<string> StylesOf(string entry, JsonObject about) => OutputOf(entry, about).Value!["cssBundle"] is { } css ? [(string)css!] : [];

    private KeyValuePair<string, JsonNode?> OutputOf(string entry, JsonObject about) =>
        about["outputs"]!.AsObject().First(o => (string?)o.Value!["entryPoint"] == EntryOf(entry));

    public void Dispose() => _esbuild?.Dispose();

    /// <summary>There can be comments and other directives before it, as in JavaScript.</summary>
    [GeneratedRegex("""\A(\s|;|//.*|/\*[\s\S]*?\*/|(['"])use (?!client)[^'"\n]*\2)*(['"])use client\3""")]
    private static partial Regex UseClient();

    [GeneratedRegex(@"\.[cm]?[jt]sx?$")]
    private static partial Regex Code();

    [GeneratedRegex(@"\bexport\s+default\b|\bas\s+default\b")]
    private static partial Regex DefaultExport();
}
