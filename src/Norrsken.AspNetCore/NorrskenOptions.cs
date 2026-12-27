namespace Norrsken;

/// <summary>Settings for <see cref="NorrskenExtensions.AddNorrsken"/>.</summary>
public sealed class NorrskenOptions
{
    /// <summary>Folder with the client build, relative to the content root.</summary>
    public string BuildPath { get; set; } = "dist";

    /// <summary>
    /// A folder that all servers can write to, and that is still there after a new version of the app. Each version puts its
    /// JavaScript and CSS there when it starts, so that a page from one version finds its files on a server with another.
    /// Anyone can get what is in the folder, so it must not have anything else.
    /// </summary>
    public string? SharedPath { get; set; }

    /// <summary>
    /// The <c>lang</c> attribute of the document. An app with <c>UseRequestLocalization</c> has the language of the request instead.
    /// </summary>
    public string Language { get; set; } = "en";
}
