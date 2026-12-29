using System.Text;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>Finds files by patterns such as ../Shared/**/*.tsx and *.{js,ts}.</summary>
internal static class Glob
{
    private static readonly HashSet<string> s_skipped = ["node_modules", "bin", "obj", ClientBuild.Folder];

    /// <summary>A link could lead to the folder that it is in.</summary>
    private static readonly EnumerationOptions s_options = new() { AttributesToSkip = FileAttributes.ReparsePoint };

    /// <param name="folder">Where the pattern starts.</param>
    /// <param name="pattern">The pattern. It can start with ../.</param>
    public static IEnumerable<string> Find(string folder, string pattern)
    {
        // What comes before the first special letter is an ordinary path.
        var parts = pattern.Replace('\\', '/').Split('/');
        var plain = parts.TakeWhile(p => p.AsSpan().IndexOfAny("*?{[") < 0).Take(parts.Length - 1).ToArray();
        var start = Path.GetFullPath(Path.Combine([folder, .. plain.Select(p => p == "" ? "/" : p)]));
        var regex = ToRegex(string.Join('/', parts[plain.Length..]));
        return All(start).Where(file => regex.IsMatch(Path.GetRelativePath(start, file).Replace('\\', '/')));
    }

    /// <summary>All files in a folder, except in those that have what others have made.</summary>
    public static IEnumerable<string> All(string folder) => !Directory.Exists(folder) ? [] : Directory.EnumerateFiles(folder, "*", s_options).Concat(
        Directory.EnumerateDirectories(folder, "*", s_options).Where(d => Path.GetFileName(d) is var name && name[0] != '.' && !s_skipped.Contains(name)).SelectMany(All));

    private static Regex ToRegex(string pattern)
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
