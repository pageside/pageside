using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>The address of a file, as the app itself has written it in its CSS, its classes or its plugins.</summary>
/// <param name="Text">What is written. Instead of what isn't known until the code runs, it has *.</param>
/// <param name="IsUrl">Whether it is in url(), and not only between quotes.</param>
/// <param name="Folders">The folders that it can start from.</param>
internal sealed partial record Address(string Text, bool IsUrl, IReadOnlyList<string> Folders)
{
    /// <summary>Finds everything in a file that can be an address. It is rather too much than too little.</summary>
    public static IEnumerable<Address> In(string text, params IReadOnlyList<string> folders)
    {
        // In CSS, there can be a \ before a letter that means something else there.
        text = Unknown().Replace(text, "*").Replace("\\", "");
        return new[] { (Kind: Url(), IsUrl: true), (Kind: Quoted(), IsUrl: false) }
            .SelectMany(k => k.Kind.Matches(text).Select(m => new Address(m.Groups["address"].Value.Split('?', '#')[0].Trim(), k.IsUrl, folders))).Where(a => a.Text != "");
    }

    /// <summary>Whether it leads to a file.</summary>
    public bool LeadsTo(string file)
    {
        var paths = Folders.Select(folder => Path.GetFullPath(Text, folder)).ToList();
        if (paths.Contains(file))
        {
            return true;
        }

        if (Text.Contains('*'))
        {
            // Something in the name has to be known.
            return Path.GetFileName(Text).Trim('*') != ""
                && paths.Exists(path => Regex.IsMatch(file, $"^{Regex.Escape(path).Replace(@"\*", @"[^/\\]*")}$", RegexOptions.CultureInvariant));
        }

        // It can begin with a short name from tsconfig.json, such as @/images/logo.svg.
        return IsUrl && Text[0] is not ('.' or '/') && !paths.Exists(File.Exists) && NodeHost.Name(file).EndsWith($"/{Text[(Text.IndexOf('/') + 1)..]}", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\$\{[^}]*\}")]
    private static partial Regex Unknown();

    [GeneratedRegex(@"url\(\s*(['""`]?)(?<address>[^\x00-\x1f]{1,500}?)\1\s*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Url();

    /// <summary>What is between two quotes, also when the first of them ends something else.</summary>
    [GeneratedRegex(@"(?<=(['""`]))(?=(?<address>[^\x00-\x1f]{1,500}?)\1)")]
    private static partial Regex Quoted();
}
