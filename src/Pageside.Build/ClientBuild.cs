using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Pageside.Build;

/// <summary>What the pages have been built to.</summary>
/// <param name="Files">What browsers can get, by name. The names have a hash of the content.</param>
/// <param name="Server">The script that renders the pages in V8.</param>
/// <param name="Pages">The files of each page, by its name.</param>
internal sealed record ClientBuild(IReadOnlyDictionary<string, byte[]> Files, string Server, IReadOnlyDictionary<string, PageFiles> Pages)
{
    /// <summary>Where the files are for browsers.</summary>
    public const string RequestPath = "/pageside";

    /// <summary>The folder with the build in a published app. Browsers can get what is in <see cref="FilesFolder"/>.</summary>
    public const string Folder = "pageside";

    /// <summary>The folder with what browsers can get.</summary>
    public const string FilesFolder = "client";

    /// <summary>Tells where a place in <see cref="Server"/> comes from. Only there during development.</summary>
    public byte[]? ServerMap { get; init; }

    public void Save(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(Path.Combine(folder, FilesFolder));
        foreach (var (name, content) in Files)
        {
            File.WriteAllBytes(Path.Combine(folder, FilesFolder, name), content);
        }

        File.WriteAllText(Path.Combine(folder, "server.js"), Server);
        File.WriteAllText(Path.Combine(folder, "pages.json"), JsonSerializer.Serialize(Pages, JsonSerializerOptions.Web));
    }

    /// <summary>Reads what <see cref="Save"/> wrote. The files for browsers are left where they are.</summary>
    public static ClientBuild Load(string folder) => new(
        new Dictionary<string, byte[]>(),
        File.ReadAllText(Path.Combine(folder, "server.js")),
        JsonSerializer.Deserialize<Dictionary<string, PageFiles>>(File.ReadAllText(Path.Combine(folder, "pages.json")), JsonSerializerOptions.Web)!);
}

/// <summary>The files that a page needs in the browser.</summary>
/// <param name="Script">Starts the page.</param>
/// <param name="Imports">What the script imports.</param>
/// <param name="Styles">The CSS.</param>
internal sealed record PageFiles(string Script, IReadOnlyList<string> Imports, IReadOnlyList<string> Styles)
{
    /// <summary>The tags that belong in the document's head.</summary>
    public string HeadTags()
    {
        var html = new StringBuilder();
        foreach (var style in Styles)
        {
            html.Append($"<link rel=\"stylesheet\" href=\"{Url(style)}\">");
        }

        // Preloading what the script imports saves a round trip.
        foreach (var import in Imports)
        {
            html.Append($"<link rel=\"modulepreload\" href=\"{Url(import)}\">");
        }

        return html.Append($"<script type=\"module\" src=\"{Url(Script)}\"></script>").ToString();
    }

    /// <summary>Where a browser gets the file.</summary>
    public static string Url(string file) => HtmlEncoder.Default.Encode($"{ClientBuild.RequestPath}/{file}");
}
