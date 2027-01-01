using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pageside.Compiler;
using Pageside.Engine;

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

    private readonly string _root = Files.WithoutLinks(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));

    /// <summary>What was in the app's own files just before the server's build read them.</summary>
    private readonly ConcurrentDictionary<string, byte[]> _hashes = new();

    /// <summary>The library for the server, and which packages were installed when it was built.</summary>
    private (ServerScript Script, (DateTime, DateTime) Installed)? _library;

    /// <summary>The npm packages for the server, as they were in the last build. It is only there during development.</summary>
    private ServerScript? _packages;

    /// <summary>Whether Preact is there in place of React.</summary>
    private bool _isPreact;

    /// <summary>What has been read of the files, as long as the packages are the same.</summary>
    private BundleCache _cache = new();
    private PostCss? _postCss;
    private Tools? _tools;
    private (DateTime, DateTime) _installed;

    /// <summary>The app's own files that run in the browser. Each of them is a file of its own there. Only during development.</summary>
    private string[] _own = [];

    /// <summary>
    /// What the scripts for the browser were called in the last build, by the names with a hash of what is in them. Only during development.
    /// </summary>
    private Dictionary<string, string>? _names;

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
            .Where(file => PageModels.DefaultExport().IsMatch(File.ReadAllText(file)))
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
        if (isDevelopment)
        {
            scripts = Rename(scripts);
        }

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
            errors.AddRange(DeadCode.Find(source, file).Select(dead => new BundleError(
                $"'{dead.Name}' does nothing here, since this file only runs on the server. Write 'use client' at the top of the file, or move the "
                + "component to a file of its own that starts with it.",
                file, dead.Line, dead.Column, source.Split('\n')[dead.Line - 1].TrimEnd('\r'))));
        }

        if (errors.Count > 0)
        {
            throw BuildErrors.ToException(errors);
        }
    }

    /// <summary>Stops the build when the browser would get the app's settings, since all of the file is sent and can have passwords in it.</summary>
    private async Task CheckSettingsAsync(Modules modules)
    {
        var errors = new List<BundleError>();
        foreach (var settings in modules.Names.Where(name => IsOwn(name) && Settings().IsMatch(name)))
        {
            var name = Path.GetFileName(settings);
            foreach (var file in modules.Names.Where(name => IsOwn(name) && modules.ImportsOf(name).Contains(settings)))
            {
                var source = await File.ReadAllTextAsync(PathTo(file));
                var import = Regex.Match(source, $"""['"][^'"\n]*{Regex.Escape(name)}""", RegexOptions.IgnoreCase);
                var (line, column) = BuildErrors.PlaceIn(source, import.Index);
                errors.Add(new(
                    $"Everyone could read '{name}', since this file runs in the browser. Put what the page needs in its view model instead.",
                    file, line, column, source.Split('\n')[line - 1].TrimEnd('\r')));
            }
        }

        if (errors.Count > 0)
        {
            throw BuildErrors.ToException(errors);
        }
    }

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
        catch (ClientBuildException) when (_own.Length > 0)
        {
            // It can be in a file that no page uses any longer.
            _own = [];
            built = await BuildScriptsAsync(entries);
        }

        if (isDevelopment && OwnIn(entries.Select(e => e.Entry), built.Modules!) is var own && !own.SequenceEqual(_own))
        {
            // Each file becomes a file of its own for the browser. Then only the ones that have changed run again when a page is
            // saved. All packages are in another one, so there is never more than one copy of the library.
            _own = own;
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

    /// <summary>
    /// Gives each script that wasn't in the last build a name that is new. An open page only runs a script once for each name, so otherwise
    /// nothing would happen when a file is changed back to what it has been before.
    /// </summary>
    private BrowserFiles Rename(BrowserFiles built)
    {
        // Packages keep their names, so that there is never more than one copy of the library.
        var scripts = built.Files.Keys.Where(n => n.EndsWith(".js", StringComparison.Ordinal) && !n.StartsWith("node_modules-", StringComparison.Ordinal));
        // The app can have been started again since the page was opened, so a number that starts over isn't enough.
        var mark = DateTime.UtcNow.Ticks.ToString("x", CultureInfo.InvariantCulture);
        _names = scripts.ToDictionary(n => n, n => _names is null ? n : _names.GetValueOrDefault(n) ?? $"{n[..^".js".Length]}-{mark}.js");
        string NameNow(string name) => _names.GetValueOrDefault(name, name);

        var files = built.Files.ToDictionary(f => NameNow(f.Key), f => !_names.ContainsKey(f.Key) ? f.Value
            : Encoding.UTF8.GetBytes(Import().Replace(Encoding.UTF8.GetString(f.Value), m => $"\"./{NameNow(m.Groups[1].Value)}\"")));
        return built with
        {
            Files = files,
            Scripts = built.Scripts.ToDictionary(s => s.Key, s => new ScriptFiles(NameNow(s.Value.File), [.. s.Value.Imports.Select(NameNow)])),
        };
    }

    private Task<BrowserFiles> BuildScriptsAsync(IEnumerable<(string Name, string Entry)> pages) =>
        BuildBrowserAsync(pages.Concat(_own.Select(m => (m.Replace("../", "").Replace('/', '.'), m))));

    /// <summary>Builds the CSS of pages that only the server has, and the images and such that are in them.</summary>
    private async Task<BrowserFiles> BuildStylesAsync(List<(string Name, bool HasIslands)> pages)
    {
        if (pages.Count == 0)
        {
            return BrowserFiles.Empty;
        }

        return await BuildBrowserAsync(pages.Select(page => (page.Name.Replace('/', '.'), WriteEntry(page.Name,
            // It comes first, so that the page can have another rule.
            $"{(page.HasIslands ? "import '@pageside/client/island.css'\n" : "")}import '{PathOf(page.Name)}'"))), hasOnlyStyles: true);
    }

    /// <param name="entries">What the files are called, and which module each begins with.</param>
    /// <param name="hasOnlyStyles">Whether the JavaScript is only there to find the CSS.</param>
    private async Task<BrowserFiles> BuildBrowserAsync(IEnumerable<(string Name, string Entry)> entries, bool hasOnlyStyles = false)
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
            HasOnlyStyles = hasOnlyStyles,
            HasPackagesApart = isDevelopment && !hasOnlyStyles,
            Load = path => NodeParts.Load(path) ?? LoadStyles(path),
        });

        var modules = new Modules(_root, bundle);
        if (!hasOnlyStyles)
        {
            await CheckSettingsAsync(modules);
        }

        // What the code imports isn't from the CSS, and there the compiler knows who asks.
        _postCss!.Check(bundle.Assets.Select(a => a.Path).Except(bundle.Modules.Values.SelectMany(imports => imports).Select(i => i.Split('?')[0])));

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
            modules);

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
                    ? "The components are in the package Pageside.Headless. Add it with: dotnet add package Pageside.Headless"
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
            var all = await BuildScriptAsync("server", entry, Aliases);
            return ([ScriptOf(all.Files[0])], new(_root, all));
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

        var bundle = await BuildScriptAsync("server", entry, aliases, hasPackagesApart: true);
        var scripts = new List<ServerScript> { await library };
        if (bundle.Files.Count > 1)
        {
            // It is only another one when the pages use something new.
            if (_packages?.Source != bundle.Files[0].Code)
            {
                _packages = KeptScriptOf(bundle.Files[0]);
            }

            scripts.Add(_packages);
        }

        return ([.. scripts, ScriptOf(bundle.Files[^1])], new(_root, bundle));
    }

    private ServerScript ScriptOf(BundledFile file) => new(file.Name, file.Code) { Map = isDevelopment ? Encoding.UTF8.GetBytes(file.Map!) : null };

    /// <summary>A large script. It takes long to make .NET code of it, so the code is kept until the next time that the app starts too.</summary>
    private ServerScript KeptScriptOf(BundledFile file)
    {
        var script = new ServerScript(file.Name, file.Code, () => Script.Load(ServerScript.Compile(file.Name, file.Code, PathTo(EntryFolder)))) { Map = Encoding.UTF8.GetBytes(file.Map!) };
        // It takes about as long as the rest of the build.
        _ = Task.Run(() => script.Code);
        return script;
    }

    /// <summary>Builds one script for the server, and one more for the packages if they are apart.</summary>
    private Task<Bundle> BuildScriptAsync(string name, string entry, Dictionary<string, string> aliases, bool hasPackagesApart = false) =>
        BundleAsync(new()
        {
            Entries = new Dictionary<string, string> { [name] = entry },
            IsScript = true,
            Conditions = ["worker", .. Conditions],
            MainFields = ["module", "main"],
            Aliases = aliases,
            Fallbacks = NodeParts.Files,
            Stubs = NodeParts.Stubs,
            Load = LoadOnServer,
            HasPackagesApart = hasPackagesApart,
        });

    /// <summary>
    /// Builds React or Preact on its own, once for each time that packages are installed. Then no .NET code has to be made of it again when
    /// the pages use something new from other packages.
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
        var script = KeptScriptOf((await BuildScriptAsync("library", entry, Aliases)).Files[0]);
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

    /// <summary>The app's own files that some modules use.</summary>
    private string[] OwnIn(IEnumerable<string> entries, Modules modules)
    {
        var found = new HashSet<string>();
        void Follow(string name)
        {
            if (found.Add(name) && (IsOwn(name) || name.StartsWith(EntryFolder, StringComparison.Ordinal)))
            {
                modules.ImportsOf(name).ForEach(Follow);
            }
        }

        foreach (var entry in entries)
        {
            Follow(entry);
        }

        return [.. found.Where(name => Code().IsMatch(name) && IsOwn(name)).Order(StringComparer.Ordinal)];
    }

    /// <summary>There can be comments and other directives before it, as in JavaScript.</summary>
    [GeneratedRegex("""\A(\s|;|//.*|/\*[\s\S]*?\*/|(['"])use (?!client)[^'"\n]*\2)*(['"])use client\3""")]
    private static partial Regex UseClient();

    [GeneratedRegex(@"\.[cm]?[jt]sx?$")]
    private static partial Regex Code();

    /// <summary>The app's settings, such as appsettings.json and appsettings.Production.json.</summary>
    [GeneratedRegex(@"(^|/)appsettings(\.[^/?]+)?\.json(\?|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Settings();

    /// <summary>Another script that a script for the browser imports.</summary>
    [GeneratedRegex("""
        "\./([^"\n]+)"
        """)]
    private static partial Regex Import();
}
