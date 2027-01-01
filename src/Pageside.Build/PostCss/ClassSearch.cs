using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>Looks for classes in files, in place of the part of Tailwind that is a program for Node.</summary>
internal sealed partial class ClassSearch
{
    /// <summary>Where Tailwind looks by itself.</summary>
    private static readonly HashSet<string> s_code = [".tsx", ".ts", ".jsx", ".js", ".mts", ".mjs", ".cts", ".cjs", ".html"];

    /// <summary>What it looks in too, in a folder that somebody has written after @source.</summary>
    private static readonly HashSet<string> s_texts = [.. s_code, ".cs", ".csjsx", ".cshtml", ".razor", ".json", ".md", ".mdx", ".txt"];

    private readonly Dictionary<string, (DateTime Changed, HashSet<string> Names)> _known = [];

    /// <param name="Base">The folder that the pattern starts from.</param>
    /// <param name="Pattern">A file, a folder or a pattern such as ../Shared/**/*.tsx.</param>
    /// <param name="Negated">Whether the files are left out.</param>
    public sealed record Source(string Base, string Pattern, bool Negated);

    /// <summary>What has been found in the app's own files, and not in packages.</summary>
    public IEnumerable<string> Own => _known.Where(f => !NodeHost.IsInPackage(f.Key)).SelectMany(f => f.Value.Names);

    /// <summary>Finds everything that can be a class.</summary>
    public HashSet<string> Find(IEnumerable<Source> sources)
    {
        var files = sources.ToLookup(s => s.Negated, FilesOf);
        var names = new HashSet<string>();
        foreach (var file in files[false].SelectMany(f => f).Except(files[true].SelectMany(f => f)).Where(f => !Secrets().IsMatch(Path.GetFileName(f))))
        {
            names.UnionWith(NamesIn(file));
        }

        return names;
    }

    private static IEnumerable<string> FilesOf(Source source)
    {
        if (source.Pattern == "**/*")
        {
            return Glob.All(Path.GetFullPath(source.Base)).Where(f => s_code.Contains(Path.GetExtension(f)));
        }

        var path = Path.GetFullPath(Path.Combine(source.Base, source.Pattern));
        return File.Exists(path) ? [path]
            : Directory.Exists(path) ? Glob.All(path).Where(f => s_texts.Contains(Path.GetExtension(f)))
            : Glob.Find(source.Base, source.Pattern);
    }

    private HashSet<string> NamesIn(string file)
    {
        var changed = File.GetLastWriteTimeUtc(file);
        if (_known.TryGetValue(file, out var known) && known.Changed == changed)
        {
            return known.Names;
        }

        try
        {
            var names = new HashSet<string>();
            ClassNames.AddTo(names, File.ReadAllText(file));
            _known[file] = (changed, names);
            return names;
        }
        catch (IOException)
        {
            // An editor can be writing it, or have taken it away. Then the pages are built again soon.
            return [];
        }
    }

    /// <summary>These have no classes, and a plugin that gets the words in them could write them in the CSS.</summary>
    [GeneratedRegex(@"^(appsettings.*\.json|secrets\.json|\.env.*|\.npmrc)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Secrets();
}
