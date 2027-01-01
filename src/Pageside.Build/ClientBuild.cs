using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pageside.Engine;

namespace Pageside.Build;

/// <summary>What the pages have been built to.</summary>
/// <param name="Files">What browsers can get, by name. The names have a hash of the content.</param>
/// <param name="Server">What an engine runs before it can render the pages. The last script has the pages.</param>
/// <param name="About">Which of the files belong to what.</param>
internal sealed record ClientBuild(IReadOnlyDictionary<string, byte[]> Files, IReadOnlyList<ServerScript> Server, ClientFiles About)
{
    /// <summary>The files of each page, by its name.</summary>
    public IReadOnlyDictionary<string, PageFiles> Pages => About.Pages;

    /// <summary>The script of each file with islands, by the name that it has in the page.</summary>
    public IReadOnlyDictionary<string, ScriptFiles> Islands => About.Islands;

    /// <summary>Where the files are for browsers.</summary>
    public const string RequestPath = "/pageside";

    /// <summary>The folder with the build in a published app. Browsers can get what is in <see cref="FilesFolder"/>.</summary>
    public const string Folder = "pageside";

    /// <summary>The folder with what browsers can get.</summary>
    public const string FilesFolder = "client";

    private const string ServerFile = "server.js";

    private static readonly string s_codeFile = $"server.{ServerScript.EngineId}.dll";

    public void Save(string folder)
    {
        Build.Files.DeleteFolder(folder);
        Directory.CreateDirectory(Path.Combine(folder, FilesFolder));
        Parallel.ForEach(Files, file =>
        {
            var path = Path.Combine(folder, FilesFolder, file.Key);
            File.WriteAllBytes(path, file.Value);
            // Most images are compressed already, and Brotli takes a while for something big.
            if (Compression.GZip.Compress(file.Value) is var smaller && smaller.Length < file.Value.Length * 0.9)
            {
                File.WriteAllBytes(path + Compression.GZip.Extension, smaller);
                File.WriteAllBytes(path + Compression.Brotli.Extension, Compression.Brotli.Compress(file.Value));
            }
        });

        var server = Server.Single();
        File.WriteAllText(Path.Combine(folder, ServerFile), server.Source);
        File.WriteAllBytes(Path.Combine(folder, s_codeFile), ServerScript.Compile(server.Name, server.Source));
        File.WriteAllText(Path.Combine(folder, "pages.json"), JsonSerializer.Serialize(About, JsonSerializerOptions.Web));
    }

    /// <summary>Reads what <see cref="Save"/> wrote. The files for browsers are left where they are.</summary>
    public static ClientBuild Load(string folder)
    {
        var server = File.ReadAllText(Path.Combine(folder, ServerFile));
        var code = Path.Combine(folder, s_codeFile);
        return new(
            new Dictionary<string, byte[]>(),
            // The app can have a newer engine than the one that published it.
            [new(ServerFile, server, () => File.Exists(code) ? ServerScript.Load(code) : Script.Load(ServerScript.Compile(ServerFile, server)))],
            JsonSerializer.Deserialize<ClientFiles>(File.ReadAllText(Path.Combine(folder, "pages.json")), JsonSerializerOptions.Web)!);
    }
}

/// <summary>What the browser needs for the pages, and for the islands in them.</summary>
internal sealed record ClientFiles(IReadOnlyDictionary<string, PageFiles> Pages, IReadOnlyDictionary<string, ScriptFiles> Islands);

/// <summary>The files that a page needs in the browser.</summary>
/// <param name="Script">Lets the browser take over the page. Only for one that starts with 'use client'.</param>
/// <param name="Styles">The CSS, also for the islands in the page.</param>
internal sealed record PageFiles(ScriptFiles? Script, IReadOnlyList<string> Styles)
{
    /// <summary>
    /// Is another one when something has changed that only the server has, so that the page has to be loaded again. Only there
    /// during development.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Version { get; init; }

    /// <summary>The tags that belong in the document's head.</summary>
    /// <param name="islands">The scripts of the islands that are in the page this time.</param>
    public string HeadTags(IEnumerable<ScriptFiles> islands)
    {
        var html = new StringBuilder();
        foreach (var style in Styles)
        {
            html.Append($"<link rel=\"stylesheet\" href=\"{Url(style)}\">");
        }

        var scripts = Script is null ? [.. islands] : (List<ScriptFiles>)[Script];
        // Preloading what the scripts import saves a round trip.
        foreach (var import in scripts.SelectMany(s => s.Imports).Distinct())
        {
            html.Append($"<link rel=\"modulepreload\" href=\"{Url(import)}\">");
        }

        foreach (var script in scripts)
        {
            html.Append($"<script type=\"module\" src=\"{Url(script.File)}\"></script>");
        }

        return html.ToString();
    }

    /// <summary>Where a browser gets the file.</summary>
    public static string Url(string file) => HtmlEncoder.Default.Encode($"{ClientBuild.RequestPath}/{file}");
}

/// <param name="File">A script that starts something.</param>
/// <param name="Imports">What it imports.</param>
internal sealed record ScriptFiles(string File, IReadOnlyList<string> Imports);
