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
internal sealed partial class ClientBuilder(string root, bool isDevelopment)
{
    private const string NodeModules = "node_modules/";

    /// <summary>
    /// Is after the path to a file that starts with 'use client', when the server needs the file itself. Without it, the server gets
    /// what makes islands of its components.
    /// </summary>
    private const string ClientMark = "?client";

    /// <summary>A module with all npm packages that the pages use, so that they are in files of their own. Only during development.</summary>
    private const string PackagesEntry = "node_modules";

    private readonly string _root = Files.WithoutLinks(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));

    /// <summary>What was in the app's own files just before the server's build read them.</summary>
    private readonly ConcurrentDictionary<string, byte[]> _hashes = new();

    /// <summary>The library for the server, and which packages were installed when it was built.</summary>
    private (ServerScript Script, (DateTime, DateTime) Installed)? _library;

    /// <summary>Whether Preact is there in place of React.</summary>
    private bool _isPreact;

    /// <summary>What has been read of the files, as long as the packages are the same.</summary>
    private BundleCache _cache = new();
    private PostCss? _postCss;
    private Tools? _tools;
    private (DateTime, DateTime) _installed;
    private (string[] Packages, string[] Own) _modules = ([], []);

    /// <summary>The app's own files that the last build read, and those that stopped it.</summary>
    public IReadOnlyCollection<string> Sources { get; private set; } = [];

    /// <summary>The files that a bundle was made of, and what each of them imports. The names are from the folder of the app.</summary>
    private sealed class Modules(string root, Bundle bundle)
    {
        private readonly Dictionary<string, List<string>> _imports = bundle.Modules.ToDictionary(m => NameOf(root, m.Key), m => m.Value.Select(i => NameOf(root, i)).ToList());

        public IEnumerable<string> Names => _imports.Keys;

        public List<string> ImportsOf(string name) => _imports[name];
    }

    /// <param name="Files">The files by their names.</param>
    /// <param name="Scripts">The script that each entry became.</param>
    /// <param name="Styles">The CSS of the entries that have any.</param>
    /// <param name="Modules">What they were made of.</param>
    private sealed record BrowserFiles(
        Dictionary<string, byte[]> Files, Dictionary<string, ScriptFiles> Scripts, Dictionary<string, string> Styles, Modules? Modules)
    {
        public static BrowserFiles Empty => new([], [], [], null);

        public IReadOnlyList<string> StylesOf(string entry) => Styles.TryGetValue(entry, out var file) ? [file] : [];
    }

    /// <exception cref="ClientBuildException">There is something wrong in the files, or a package can't be installed.</exception>
    public async Task<ClientBuild> BuildAsync()
    {
        try
        {
            return await BuildPagesAsync();
        }
        catch (ClientBuildException e)
        {
            Sources = [.. Sources, .. e.Files.Where(IsOwn).Select(PathTo)];
            throw;
        }
    }

    private async Task<ClientBuild> BuildPagesAsync()
    {
        await PrepareAsync();
        await _postCss!.RefreshAsync();
        var pages = Directory.EnumerateFiles(Path.Combine(_root, "Pages"), "*.tsx", SearchOption.AllDirectories)
            // A component that isn't a page can be in the same folder.
            .Where(file => DefaultExport().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(Path.Combine(_root, "Pages"), file)[..^".tsx".Length].Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToLookup(page => IsClient(PathOf(page)));

        // It tells which files the pages use, and which of those that run in the browser.
        var (server, modules) = await BuildServerAsync([.. pages[false]], [.. pages[true]]);
        Sources = [.. modules.Names.Where(IsOwn).Select(name => PathTo(WithoutMark(name))), .. _postCss.Sources];
        var onServer = pages[false].ToDictionary(page => page, page => FilesOnServer(page, modules));
        await CheckAsync([.. onServer.Values.SelectMany(f => f.Own).Distinct()]);

        var islands = onServer.Values.SelectMany(f => f.Islands).Distinct().Order(StringComparer.Ordinal).ToList();
        var building = BuildStylesAsync([.. pages[false].Select(page => (page, onServer[page].Islands.Count > 0))]);
        var scripts = await BuildScriptsAsync([.. pages[true]], islands);
        var styles = await building;
        var clientPages = pages[true].ToDictionary(page => page, page => new PageFiles(scripts.Scripts[page], scripts.StylesOf(page)));
        var staticPages = pages[false].ToDictionary(page => page, page => new PageFiles(null, styles.StylesOf(page))
        {
            Version = isDevelopment ? VersionOf(onServer[page].Own) : null,
        });
        foreach (var (name, content) in scripts.Files)
        {
            styles.Files[name] = content;
        }

        return new(styles.Files, server, new(
            clientPages.Concat(staticPages).OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(),
            islands.ToDictionary(NameOf, island => scripts.Scripts[EntryOfIsland(island)])));
    }

    /// <summary>Whether a file starts with 'use client', so that what it exports runs in the browser too.</summary>
    private static bool IsClient(string path) => UseClient().IsMatch(File.ReadAllText(path));

    /// <summary>What a page that only the server has uses: the app's own files, and those with islands.</summary>
    private static (IReadOnlyCollection<string> Own, IReadOnlyCollection<string> Islands) FilesOnServer(string page, Modules modules)
    {
        var (own, islands) = (new HashSet<string>(), new HashSet<string>());
        void Follow(string name)
        {
            if (modules.ImportsOf(name).Contains(name + ClientMark))
            {
                islands.Add(name);
            }
            else if (IsOwn(name) && own.Add(name))
            {
                modules.ImportsOf(name).ForEach(Follow);
            }
        }

        Follow($"Pages/{page}.tsx");
        return (own, islands);
    }

    /// <summary>Stops the build when something in the files would do nothing, since it needs the browser.</summary>
    private async Task CheckAsync(IReadOnlyCollection<string> files)
    {
        var errors = new List<BundleError>();
        foreach (var file in files.Where(f => Code().IsMatch(f)))
        {
            var source = await File.ReadAllTextAsync(PathTo(file));
            errors.AddRange(FindDead(Contents.Of(source, file)).Select(dead => new BundleError(
                $"'{dead.Name}' does nothing here, since this file only runs on the server. Write 'use client' at the top of the file, or move the "
                + "component to a file of its own that starts with it.",
                file, dead.Line, dead.Column, source.Split('\n')[dead.Line - 1].TrimEnd('\r'))));
        }

        if (errors.Count > 0)
        {
            throw BuildErrors.ToException(errors);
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
            _cache = new();
            _postCss = new(_root, PathTo(EntryFolder), isDevelopment, BundleFilesAsync);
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

        if (isDevelopment)
        {
            // They have what keeps the state of a page when it is saved.
            _tools ??= await Tools.GetAsync();
        }
    }

    /// <summary>Builds what the browser takes over: whole pages, and the files with islands.</summary>
    private async Task<BrowserFiles> BuildScriptsAsync(List<string> pages, List<string> islands)
    {
        if (pages.Count + islands.Count == 0)
        {
            return BrowserFiles.Empty;
        }

        var client = $"{Client}/{(isDevelopment ? "development" : "browser")}.ts";
        List<(string Name, string Entry)> entries =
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
        BrowserFiles built;
        try
        {
            built = await BuildScriptsAsync(entries);
        }
        catch (ClientBuildException) when (_modules.Own.Length > 0)
        {
            // It can be in a file that no page uses any longer.
            _modules = ([], []);
            built = await BuildScriptsAsync(entries);
        }

        if (isDevelopment && ModulesOf(entries.Select(e => e.Entry), built.Modules!) is var modules
            && !(modules.Packages.SequenceEqual(_modules.Packages) && modules.Own.SequenceEqual(_modules.Own)))
        {
            // Each file becomes a file of its own for the browser. Then only the ones that have changed run again when a page is
            // saved, and there is never more than one copy of the library.
            _modules = modules;
            built = await BuildScriptsAsync(entries);
        }

        // The page around an island has its CSS.
        foreach (var style in islands.SelectMany(island => built.StylesOf(EntryOfIsland(island))))
        {
            built.Files.Remove(style);
            built.Files.Remove($"{style}.map");
        }

        return built;
    }

    private Task<BrowserFiles> BuildScriptsAsync(IEnumerable<(string Name, string Entry)> pages)
    {
        var entries = pages.ToList();
        if (_modules.Packages.Length > 0)
        {
            entries.Add((PackagesEntry, WriteEntry($".{PackagesEntry}", string.Concat(_modules.Packages.Select((name, i) => $"export * as p{i} from '{PathTo(name)}'\n")))));
        }

        entries.AddRange(_modules.Own.Select(m => (m.Replace("../", "").Replace('/', '.'), m)));
        return BuildBrowserAsync(entries);
    }

    /// <summary>Builds the CSS of pages that only the server has, and the images and such that are in them.</summary>
    private async Task<BrowserFiles> BuildStylesAsync(List<(string Name, bool HasIslands)> pages)
    {
        if (pages.Count == 0)
        {
            return BrowserFiles.Empty;
        }

        var built = await BuildBrowserAsync(pages.Select(page => (page.Name.Replace('/', '.'), WriteEntry(page.Name,
            // It comes first, so that the page can have another rule.
            $"{(page.HasIslands ? "import '@pageside/client/island.css'\n" : "")}import '{PathOf(page.Name)}'"))));
        // The JavaScript is only there to find them.
        foreach (var script in built.Files.Keys.Where(f => f.EndsWith(".js", StringComparison.Ordinal) || f.EndsWith(".js.map", StringComparison.Ordinal)).ToList())
        {
            built.Files.Remove(script);
        }

        return built;
    }

    /// <param name="entries">What the files are called, and which module each begins with.</param>
    private async Task<BrowserFiles> BuildBrowserAsync(IEnumerable<(string Name, string Entry)> entries)
    {
        var names = new Dictionary<string, string>();
        foreach (var (name, entry) in entries)
        {
            // Two can have the same name, such as Orders.Index.tsx and Orders/Index.tsx.
            var unique = name;
            while (!names.TryAdd(unique, entry))
            {
                unique += "_";
            }
        }

        var bundle = await BundleAsync(new()
        {
            Entries = names,
            IsMinified = !isDevelopment,
            Conditions = ["browser", .. Conditions],
            Aliases = isDevelopment
                ? new Dictionary<string, string>(Aliases) { ["react-refresh/runtime"] = Tool("react-refresh/runtime.js"), ["@prefresh/core"] = Tool("@prefresh/core/src/index.js") }
                : Aliases,
            Fallbacks = NodeParts.Files,
            Stubs = NodeParts.Stubs,
            RefreshSource = isDevelopment ? $"{Client}/refresh.ts" : null,
            Load = path => NodeParts.Load(path) ?? LoadStyles(path),
        });

        var files = bundle.Assets.ToDictionary(a => a.Name, a => File.ReadAllBytes(a.Path));
        foreach (var file in bundle.Files.Concat(bundle.Styles))
        {
            var comment = file.Map is null ? "" : file.Name.EndsWith(".css", StringComparison.Ordinal) ? $"/*# sourceMappingURL={file.Name}.map */\n" : $"//# sourceMappingURL={file.Name}.map\n";
            files[file.Name] = Encoding.UTF8.GetBytes(file.Code + comment);
            if (file.Map is not null)
            {
                files[$"{file.Name}.map"] = Encoding.UTF8.GetBytes(file.Map);
            }
        }

        var imports = bundle.Files.ToDictionary(f => f.Name, f => f.Imports);
        return new(
            files,
            bundle.Files.Where(f => f.Entry is not null).ToDictionary(f => PageOf(names[f.Entry!]), f => new ScriptFiles(f.Name, ImportsOf(f.Name))),
            bundle.Styles.ToDictionary(f => PageOf(names[f.Entry!]), f => f.Name),
            new(_root, bundle));

        // All that has to be there before the script can run.
        List<string> ImportsOf(string script)
        {
            var found = new List<string>();
            Collect(script);
            return found;

            void Collect(string file)
            {
                foreach (var import in imports[file].Where(i => !found.Contains(i)))
                {
                    found.Add(import);
                    Collect(import);
                }
            }
        }
    }

    /// <exception cref="ClientBuildException">There is something wrong in the files.</exception>
    private async Task<Bundle> BundleAsync(BundleOptions options)
    {
        while (true)
        {
            Bundle? built = null;
            try
            {
                built = await BundleFilesAsync(options);
            }
            catch (ClientBuildException) when (_postCss!.HasMissing)
            {
                // It can be about a class that isn't there yet.
            }

            // It is only done again the first time that a page imports a file with CSS. What has been read isn't read again.
            if (!await _postCss!.MakeAsync() && built is not null)
            {
                return built;
            }
        }
    }

    /// <exception cref="ClientBuildException">There is something wrong in the files.</exception>
    private async Task<Bundle> BundleFilesAsync(BundleOptions options)
    {
        try
        {
            return await Bundler.BundleAsync(options with
            {
                Root = _root,
                Cache = _cache,
                Constants = new Dictionary<string, string> { ["process.env.NODE_ENV"] = isDevelopment ? "development" : "production" },
                PublicPath = ClientBuild.RequestPath,
            });
        }
        catch (BundleException e)
        {
            // Pageside.Headless puts them there when the app is built.
            var hasHeadless = File.Exists(PathTo($"{NodeModules}@pageside/headless/package.json"));
            throw BuildErrors.ToException(e.Errors.Select(error => error with
            {
                Path = error.Path is null ? null : NameOf(_root, error.Path),
                Message = !hasHeadless && error.Import?.StartsWith("@pageside/headless/", StringComparison.Ordinal) == true
                    ? "The components are in the package Pageside.Headless. Add it with: dotnet add package Pageside.Headless --prerelease"
                    : error.Message,
            }));
        }
    }

    /// <summary>A file in one of the packages that Pageside builds with.</summary>
    private string Tool(string file) => $"{_tools!.Folder.Replace('\\', '/')}/node_modules/{file}";

    private async Task<(IReadOnlyList<ServerScript> Scripts, Modules Modules)> BuildServerAsync(List<string> pages, List<string> clientPages)
    {
        var entry = WriteEntry(".server", $$"""
            import { serve } from '{{Client}}/server.ts'
            serve(
              { {{string.Join(", ", pages.Select(page => $"'{page}': () => require('{PathOf(page)}')"))}} },
              { {{string.Join(", ", clientPages.Select(page => $"'{page}': () => require('{PathOf(page)}{ClientMark}')"))}} },
            )
            """);
        if (!isDevelopment)
        {
            var (all, modules) = await BuildScriptAsync("server", entry, Aliases);
            return ([all], modules);
        }

        var library = BuildLibraryAsync();
        var aliases = new Dictionary<string, string>(Aliases);
        foreach (var name in LibraryModules)
        {
            aliases[$"{name}$"] = PathTo(WriteEntry($".library/{name}", $"module.exports = {LibraryVariable}['{name}']"));
        }

        if (_isPreact)
        {
            aliases["react$"] = aliases["react-dom$"] = aliases["preact/compat$"];
        }

        var (server, own) = await BuildScriptAsync("server", entry, aliases);
        return ([await library, server], own);
    }

    /// <summary>Builds one script for the server.</summary>
    private async Task<(ServerScript Script, Modules Modules)> BuildScriptAsync(string name, string entry, Dictionary<string, string> aliases, Func<string, byte[]>? getCode = null)
    {
        var bundle = await BundleAsync(new()
        {
            Entries = new Dictionary<string, string> { [name] = entry },
            IsScript = true,
            Conditions = ["worker", .. Conditions],
            MainFields = ["module", "main"],
            Aliases = aliases,
            Fallbacks = NodeParts.Files,
            Stubs = NodeParts.Stubs,
            Load = LoadOnServer,
        });
        var file = bundle.Files.Single();
        return (new(file.Name, file.Code, getCode is null ? null : () => getCode(file.Code)) { Map = isDevelopment ? Encoding.UTF8.GetBytes(file.Map!) : null }, new(_root, bundle));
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
        var (script, _) = await BuildScriptAsync("library", entry, Aliases, source => ServerScript.Compile("library.js", source, PathTo(EntryFolder)));
        // It takes about as long as the rest of the build.
        _ = Task.Run(() => script.Code);
        _library = (script, _installed);
        return script;
    }

    private const string LibraryVariable = "globalThis.__pagesideLibrary";

    /// <summary>What the server has in a script of its own during development.</summary>
    private string[] LibraryModules => _isPreact
        ? ["preact", "preact/compat", "preact/hooks", "preact/jsx-runtime", "preact-render-to-string"]
        : ["react", "react/jsx-runtime", "react-dom", "react-dom/server.browser"];

    /// <summary>
    /// What imports become when Preact is there in place of React, also in packages from npm. Everything has to use the one in the app,
    /// so it is there for itself too.
    /// </summary>
    private Dictionary<string, string> Aliases => !_isPreact ? [] : new()
    {
        ["react"] = "preact/compat",
        ["react-dom"] = "preact/compat",
        // The other one needs Node.
        ["react-dom/server$"] = "preact/compat/server.browser",
        ["preact"] = "preact",
        ["preact-render-to-string"] = "preact-render-to-string",
    };

    /// <summary>Where the JavaScript is that is Pageside's own for the library.</summary>
    private string Client => $"@pageside/client/{(_isPreact ? "preact" : "react")}";

    /// <summary>Which files to choose from the packages.</summary>
    private string[] Conditions => ["module", isDevelopment ? "development" : "production"];

    private static string WithoutMark(string name) => name.EndsWith(ClientMark, StringComparison.Ordinal) ? name[..^ClientMark.Length] : name;

    /// <summary>What a file is called in the page, and what its script is called.</summary>
    private static string NameOf(string file)
    {
        var name = file.Replace("../", "").Replace('/', '.');
        return Code().Replace(name.StartsWith("Pages.", StringComparison.Ordinal) ? name["Pages.".Length..] : name, "");
    }

    private static string EntryOfIsland(string file) => $".islands/{NameOf(file)}";

    private string PathOf(string page) => $"{_root.Replace('\\', '/')}/Pages/{page}.tsx";

    /// <summary>What a file is called here: its path from the folder of the app.</summary>
    private static string NameOf(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>The path to a file with a name from <see cref="NameOf(string, string)"/>, as it can be written in an import.</summary>
    private string PathTo(string name) => Path.GetFullPath(Path.Combine(_root, name)).Replace('\\', '/');

    /// <summary>Where modules are that only the build needs.</summary>
    private string EntryFolder => $"{NodeModules}.pageside/{(isDevelopment ? "development" : "production")}/";

    private string EntryOf(string page) => $"{EntryFolder}{page}.js";

    /// <summary>The page or the island that an entry is for.</summary>
    private string PageOf(string entry) => entry.StartsWith(EntryFolder, StringComparison.Ordinal) ? entry[EntryFolder.Length..^".js".Length] : entry;

    private string WriteEntry(string name, string content)
    {
        Files.Update(PathTo(EntryOf(name)), content);
        return EntryOf(name);
    }

    /// <summary>What the server has in place of what is in a file, or nothing if it is the file itself.</summary>
    private string? LoadOnServer(string path)
    {
        var name = NameOf(_root, path);
        if (!IsOwn(name))
        {
            return NodeParts.Load(path);
        }

        if (isDevelopment)
        {
            _hashes[WithoutMark(name)] = SHA256.HashData(File.ReadAllBytes(PathTo(WithoutMark(name))));
        }

        return LoadStyles(path) ?? (Code().IsMatch(name) && IsClient(path) ? IslandsIn(name) : null);
    }

    /// <summary>The CSS that PostCSS makes of one of the app's own files, which has to be the same on the server as in the browser.</summary>
    private string? LoadStyles(string path) => path.EndsWith(".css", StringComparison.Ordinal) && IsOwn(NameOf(_root, path)) ? _postCss!.Load(path) : null;

    /// <summary>
    /// What the server has in place of a file that starts with 'use client'. It has the same names, but each component becomes an
    /// island when a page that only the server has uses it.
    /// </summary>
    private string? IslandsIn(string file)
    {
        IReadOnlyList<string> names;
        try
        {
            names = Contents.Of(File.ReadAllText(PathTo(file)), file).Exports;
        }
        catch (SyntaxException)
        {
            // The compiler finds the same when it reads the file, and tells where it is.
            return null;
        }

        return $$"""
            import { island } from '{{Client}}/island.ts'
            import * as client from '{{PathTo(file)}}{{ClientMark}}'
            {{string.Concat(names.Select((name, i) => $"const c{i} = island(client['{name}'], '{NameOf(file)}', '{name}')\n"))}}
            export { {{string.Join(", ", names.Select((name, i) => $"c{i} as '{name}'"))}} }
            """;
    }

    /// <summary>Whether a file is the app's and not from an npm package.</summary>
    private static bool IsOwn(string name) => !name.Contains(NodeModules, StringComparison.Ordinal);

    /// <summary>The modules that the pages use: those from npm packages that the app's own files import, and the app's own.</summary>
    private (string[] Packages, string[] Own) ModulesOf(IEnumerable<string> entries, Modules modules)
    {
        var found = new HashSet<string>();
        void Follow(string name)
        {
            // What a package imports comes with it.
            if (found.Add(name) && (IsOwn(name) || name.StartsWith(EntryFolder, StringComparison.Ordinal)))
            {
                modules.ImportsOf(name).ForEach(Follow);
            }
        }

        foreach (var entry in entries)
        {
            Follow(entry);
        }

        var code = found.Where(name => Code().IsMatch(name) && !name.StartsWith(EntryFolder, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToLookup(IsOwn);
        return ([.. code[false]], [.. code[true]]);
    }

    /// <summary>There can be comments and other directives before it, as in JavaScript.</summary>
    [GeneratedRegex("""\A(\s|;|//.*|/\*[\s\S]*?\*/|(['"])use (?!client)[^'"\n]*\2)*(['"])use client\3""")]
    private static partial Regex UseClient();

    [GeneratedRegex(@"\.[cm]?[jt]sx?$")]
    private static partial Regex Code();

    [GeneratedRegex(@"\bexport\s+default\b|\bas\s+default\b")]
    private static partial Regex DefaultExport();
}
