using System.Text;
using Pageside.Compiler;

namespace Pageside.Build;

/// <summary>Writes what is wrong in the files, for the one who writes the pages.</summary>
internal static class BuildErrors
{
    public static ClientBuildException ToException(IEnumerable<BundleError> errors)
    {
        var all = errors.ToList();
        return new ClientBuildException(string.Join("\n\n", all.Select(Write)))
        {
            Files = [.. all.Select(e => e.Path).OfType<string>()],
            ForMSBuild = string.Join('\n', all.Select(e => e.Path is null ? $"Pageside : error : {e.Message}" : e.ToString())),
        };
    }

    /// <summary>The line and the column of a position in a file. Both are from 1.</summary>
    public static (int Line, int Column) PlaceIn(string source, int position)
    {
        var before = source.AsSpan(0, position);
        return (before.Count('\n') + 1, position - before.LastIndexOf('\n'));
    }

    /// <summary>The line with the error, and a mark under it.</summary>
    private static string Write(BundleError error)
    {
        if (error.Line == 0)
        {
            return error.Path is null ? error.Message : $"{error.Path}: {error.Message}";
        }

        // A tab is as wide in both lines.
        var before = string.Concat(error.LineText.Take(error.Column - 1).Select(c => c == '\t' ? c : ' '));
        return new StringBuilder($"{error.Path}:{error.Line}:{error.Column}: {error.Message}\n\n")
            .Append($"  {error.Line} | {error.LineText}\n").Append($"  {new string(' ', $"{error.Line}".Length)} | {before}^").ToString();
    }
}
