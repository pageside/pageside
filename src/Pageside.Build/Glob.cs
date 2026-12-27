using System.Text;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>Finds files by patterns such as ./pages/**/*.tsx and *.{js,ts}.</summary>
internal static class Glob
{
    private static readonly HashSet<string> s_skipped = ["node_modules", "bin", "obj", ClientBuild.Folder];

    /// <param name="folder">Where the pattern starts.</param>
    /// <param name="pattern">The pattern. It can start with ../.</param>
    /// <returns>The files, and the folder that all of them are in.</returns>
    public static (string Folder, IEnumerable<string> Files) Find(string folder, string pattern)
    {
        // What comes before the first special letter is an ordinary path.
        var parts = pattern.Replace('\\', '/').Split('/');
        var plain = parts.TakeWhile(p => p.AsSpan().IndexOfAny("*?{[") < 0).Take(parts.Length - 1).ToArray();
        var start = Path.GetFullPath(Path.Combine([folder, .. plain.Select(p => p == "" ? "/" : p)]));
        var regex = ToRegex(string.Join('/', parts[plain.Length..]));
        return (start, All(start).Where(file => regex.IsMatch(Path.GetRelativePath(start, file).Replace('\\', '/'))));
    }

    /// <summary>All files in a folder, except in those that aren't the app's own.</summary>
    private static IEnumerable<string> All(string folder) => !Directory.Exists(folder) ? [] : Directory.GetFiles(folder).Order(StringComparer.Ordinal).Concat(
        Directory.GetDirectories(folder).Order(StringComparer.Ordinal).Where(d => Path.GetFileName(d) is var name && !name.StartsWith('.') && !s_skipped.Contains(name)).SelectMany(All));

    public static Regex ToRegex(string pattern)
    {
        var regex = new StringBuilder("^");
        var depth = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            switch (pattern[i])
            {
                case '*' when pattern.AsSpan(i).StartsWith("**/"):
                    regex.Append("(?:[^/]+/)*");
                    i += 2;
                    break;
                case '*' when pattern.AsSpan(i).StartsWith("**"):
                    regex.Append(".*");
                    i++;
                    break;
                case '*':
                    regex.Append("[^/]*");
                    break;
                case '?':
                    regex.Append("[^/]");
                    break;
                case '{':
                    regex.Append("(?:");
                    depth++;
                    break;
                case '}' when depth > 0:
                    regex.Append(')');
                    depth--;
                    break;
                case ',' when depth > 0:
                    regex.Append('|');
                    break;
                case '[' when pattern.IndexOf(']', i) is var end and > 0:
                    regex.Append(pattern[i..(end + 1)].Replace("[!", "[^"));
                    i = end;
                    break;
                default:
                    regex.Append(Regex.Escape(pattern[i].ToString()));
                    break;
            }
        }

        return new(regex.Append('$').ToString());
    }
}
