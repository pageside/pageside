using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Reflection.Metadata;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Primitives;

[assembly: MetadataUpdateHandler(typeof(Pageside.DotNetPages))]

namespace Pageside;

/// <summary>A page that .NET renders. Generated code implements it.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IDotNetPage
{
    /// <summary>
    /// Returns the whole document as HTML, and the islands in it. It must be what the page's JavaScript expects to take over, if it
    /// has any.
    /// </summary>
    /// <param name="model">The view model.</param>
    /// <param name="language">The <c>lang</c> attribute of the document.</param>
    /// <param name="islands">Finds an island by its name.</param>
    (string Html, IReadOnlyCollection<IDotNetIsland> Islands) Render(object model, string language, Func<string, IDotNetIsland> islands);

    /// <summary>
    /// Returns what the page's JavaScript needs of the view model as JSON, safe to place inside HTML. A page that only the server has
    /// returns null.
    /// </summary>
    string? Json(object model);

    /// <summary>The JavaScript of the page itself, or an empty string for a page that only the server has.</summary>
    string OwnScript { get; }

    /// <summary>The files that the browser needs. The first script starts the page, if the browser takes it over.</summary>
    /// <param name="app">Has the files that the page shares with others.</param>
    IReadOnlyList<PageAsset> Assets(AppScripts app);

    /// <summary>The methods on the server that the page's JavaScript calls.</summary>
    IReadOnlyList<ServerCall> Calls();

    /// <summary>JavaScript that has to run before the browser shows anything, on a page that has other JavaScript.</summary>
    string EarlyScript { get; }
}

/// <summary>
/// A component that the browser takes over, on a page that only the server has. Generated code implements it.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IDotNetIsland
{
    /// <summary>What it is called in the page. There is only one with the name in the app.</summary>
    string Name { get; }

    /// <summary>The JavaScript of the island itself.</summary>
    string OwnScript { get; }

    /// <summary>The scripts that the browser needs. The first one starts the island.</summary>
    /// <param name="app">Has the files that the island shares with others.</param>
    IReadOnlyList<PageAsset> Assets(AppScripts app);

    /// <summary>The methods on the server that the page's JavaScript calls.</summary>
    IReadOnlyList<ServerCall> Calls();
}

/// <summary>
/// The JavaScript of all pages and islands in the app. They share some files, and each of those only has what any of them uses.
/// </summary>
/// <param name="own">See <see cref="IDotNetPage.OwnScript"/>.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class AppScripts(IReadOnlyList<string> own)
{
    private readonly Dictionary<object, PageAsset> _shared = [];

    /// <summary>What each page and island has for itself.</summary>
    public IReadOnlyList<string> Own { get; } = own;

    /// <summary>Returns a file that several of them have, and makes it the first time.</summary>
    /// <param name="key">Is the same each time.</param>
    /// <param name="make">Makes the file.</param>
    public PageAsset Share(object key, Func<PageAsset> make) => _shared.TryGetValue(key, out var file) ? file : _shared[key] = make();
}

/// <summary>A file for the browser that is in the app itself.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class PageAsset(string name, string extension, string content)
{
    private readonly ConcurrentDictionary<Compression, byte[]> _compressed = [];

    /// <summary>What is in the file.</summary>
    public byte[] Content { get; } = Encoding.UTF8.GetBytes(content);

    /// <summary>The name, with a hash of the content so that browsers can keep the file.</summary>
    public string File => field ??= $"{name}-{Convert.ToHexStringLower(SHA256.HashData(Content))[..10]}.{extension}";

    internal bool IsStyle => extension == "css";

    /// <summary>What is in the file, made smaller. It takes some milliseconds the first time.</summary>
    internal byte[] Compressed(Compression compression) => _compressed.GetOrAdd(compression, c => c.Compress(Content));
}

/// <summary>Tells which page shows a view model in the same assembly. Generated code has it.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class DotNetPageAttribute(Type model, Type page) : Attribute
{
    /// <summary>The type of the view model.</summary>
    public Type Model { get; } = model;

    /// <summary>A type that implements <see cref="IDotNetPage"/>.</summary>
    public Type Page { get; } = page;
}

/// <summary>Tells that there is an island in the same assembly. Generated code has it.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class DotNetIslandAttribute(Type island) : Attribute
{
    /// <summary>A type that implements <see cref="IDotNetIsland"/>.</summary>
    public Type Island { get; } = island;
}

/// <summary>Finds the pages that .NET renders, and their files.</summary>
internal sealed class DotNetPages(IWebHostEnvironment environment)
{
    /// <summary>Goes up when <c>dotnet watch</c> has changed the running app.</summary>
    private static int s_version;

    private static CancellationTokenSource s_changed = new();

    private volatile Known? _known;

    public bool Any => Current.Pages.Count > 0;

    /// <summary>Whether the app has mapped the calls.</summary>
    public bool HasEndpoints { get; set; }

    public IEnumerable<ServerCall> Calls => Current.Pages.Values.SelectMany(p => p.Calls).Concat(Current.Islands.Values.SelectMany(i => i.Calls));

    public DotNetPage? Find(Type model) => Current.Pages.GetValueOrDefault(model);

    public RenderedPage Render(DotNetPage page, string name, object model, string language)
    {
        var known = Current;
        var (html, islands) = page.Page.Render(model, language, island => known.Islands[island].Island);
        var used = islands.Select(i => known.Islands[i.Name]).ToList();
        if (!HasEndpoints && page.Calls.Count + used.Sum(i => i.Calls.Count) > 0)
        {
            throw new InvalidOperationException($"'{name}' calls the server. Add 'app.MapServerCalls()' in Program.cs.");
        }

        return new(html, HeadTags([page.Assets, .. used.Select(i => i.Assets)], page.Page.EarlyScript), page.Page.Json(model));
    }

    /// <summary>The tags that belong in the document's head.</summary>
    /// <param name="files">The files of the page, and those of each island in it.</param>
    /// <param name="earlyScript">See <see cref="IDotNetPage.EarlyScript"/>.</param>
    private static string HeadTags(IReadOnlyList<IReadOnlyList<PageAsset>> files, string earlyScript)
    {
        var scripts = files.Select(f => f.Where(a => !a.IsStyle).ToList()).Where(f => f.Count > 0).ToList();
        return string.Concat(
            [
                scripts.Count == 0 ? "" : $"<script>{earlyScript}</script>",
                .. files.SelectMany(f => f).Where(a => a.IsStyle).Select(a => $"<link rel=\"stylesheet\" href=\"{PagesideExtensions.RequestPath}/{a.File}\">"),
                // The first ones import the others. Preloading them saves a round trip.
                .. scripts.SelectMany(s => s.Skip(1)).Select(a => a.File).Distinct().Select(file => $"<link rel=\"modulepreload\" href=\"{PagesideExtensions.RequestPath}/{file}\">"),
                .. scripts.Select(s => $"<script type=\"module\" src=\"{PagesideExtensions.RequestPath}/{s[0].File}\"></script>"),
            ]);
    }

    public IEnumerable<PageAsset> Files => Current.Files.Values;

    public PageAsset? FindFile(string name) => Current.Files.GetValueOrDefault(name);

    private Known Current
    {
        get
        {
            var version = s_version;
            return _known is { } known && known.Version == version ? known : _known = Read(version);
        }
    }

    internal static void ClearCache(Type[]? _)
    {
        Interlocked.Increment(ref s_version);
        Interlocked.Exchange(ref s_changed, new()).Cancel();
    }

    /// <summary>Tells when <c>dotnet watch</c> has changed the running app.</summary>
    internal static IChangeToken GetChangeToken() => new CancellationChangeToken(s_changed.Token);

    private Known Read(int version)
    {
        var assemblies = AppAssemblies.Of(environment);
        var foundPages = assemblies.SelectMany(a => a.GetCustomAttributes<DotNetPageAttribute>())
            // dotnet watch adds a changed page's attribute again, and keeps the first.
            .GroupBy(a => a.Model)
            .ToDictionary(g => g.Key, g => (IDotNetPage)Activator.CreateInstance(g.Last().Page)!);
        var foundIslands = assemblies.SelectMany(a => a.GetCustomAttributes<DotNetIslandAttribute>())
            .Select(a => (IDotNetIsland)Activator.CreateInstance(a.Island)!)
            .GroupBy(i => i.Name).ToDictionary(g => g.Key, g => g.Last());
        var scripts = new AppScripts([.. foundPages.Values.Select(p => p.OwnScript), .. foundIslands.Values.Select(i => i.OwnScript)]);
        var pages = foundPages.ToDictionary(p => p.Key, p => new DotNetPage(p.Value, p.Value.Assets(scripts), p.Value.Calls()));
        var islands = foundIslands.ToDictionary(i => i.Key, i => new DotNetIsland(i.Value, i.Value.Assets(scripts), i.Value.Calls()));
        var files = pages.Values.SelectMany(p => p.Assets).Concat(islands.Values.SelectMany(i => i.Assets)).Append(BrowserErrors.Script)
            .DistinctBy(a => a.File).ToDictionary(a => a.File);
        return new(version, pages, islands, files);
    }

    private sealed record Known(
        int Version, Dictionary<Type, DotNetPage> Pages, Dictionary<string, DotNetIsland> Islands, Dictionary<string, PageAsset> Files);
}

/// <summary>A page that .NET renders, its files, and what it calls on the server.</summary>
internal sealed record DotNetPage(IDotNetPage Page, IReadOnlyList<PageAsset> Assets, IReadOnlyList<ServerCall> Calls);

/// <summary>An island, its files, and what it calls on the server.</summary>
internal sealed record DotNetIsland(IDotNetIsland Island, IReadOnlyList<PageAsset> Assets, IReadOnlyList<ServerCall> Calls);

/// <summary>Finds the assemblies that can have view models: the app, and what it references that uses Pageside.</summary>
internal static class AppAssemblies
{
    // They stay the same while the app runs, and can't always be asked again after a change by dotnet watch.
    private static readonly ConcurrentDictionary<string, Assembly[]> s_known = new();

    public static Assembly[] Of(IWebHostEnvironment environment) => s_known.GetOrAdd(environment.ApplicationName, name =>
    {
        var pageside = typeof(PageAttribute).Assembly.GetName().Name;
        var app = Assembly.Load(name);
        return
        [
            app,
            .. app.GetReferencedAssemblies()
                .Where(reference => reference.Name != pageside)
                .Select(TryLoad).OfType<Assembly>()
                .Where(assembly => assembly.GetReferencedAssemblies().Any(reference => reference.Name == pageside)),
        ];
    });

    private static Assembly? TryLoad(AssemblyName name)
    {
        try
        {
            return Assembly.Load(name);
        }
        catch (IOException)
        {
            // What isn't there can't have been used.
            return null;
        }
    }
}
