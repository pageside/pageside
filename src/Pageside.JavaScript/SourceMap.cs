using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pageside;

/// <summary>Finds out where in the source files a place in the built file comes from.</summary>
internal static class SourceMap
{
    /// <summary>Replaces the places in a stack trace.</summary>
    /// <param name="stack">The stack trace.</param>
    /// <param name="file">Name of the built file.</param>
    /// <param name="map">The source map from esbuild.</param>
    /// <param name="root">The folder of the app.</param>
    public static string Translate(string stack, string file, byte[] map, string root)
    {
        using var json = JsonDocument.Parse(map);
        var sources = json.RootElement.GetProperty("sources").EnumerateArray()
            // They are written from the folder with the built file, which would have been in the app.
            .Select(s => Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(root, "output", s.GetString()!))).Replace('\\', '/')).ToArray();
        var lines = json.RootElement.GetProperty("mappings").GetString()!.Split(';');
        var starts = Starts(lines);
        // A source file can have the same name, in a folder.
        return Regex.Replace(stack, $@"(?<=[ (]){Regex.Escape(file)}:(\d+):(\d+)", match =>
        {
            var (line, column) = (int.Parse(match.Groups[1].Value) - 1, int.Parse(match.Groups[2].Value) - 1);
            if (line >= lines.Length)
            {
                return match.Value;
            }

            (int Source, int Line, int Column)? found = null;
            var at = starts[line];
            foreach (var segment in lines[line].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Next(ref at, segment))
                {
                    continue;
                }

                if (at.Generated > column)
                {
                    break;
                }

                found = (at.Source, at.Line, at.Column);
            }

            return found is { } place ? $"{sources[place.Source]}:{place.Line + 1}:{place.Column + 1}" : match.Value;
        });
    }

    /// <summary>Each place is written as the difference from the one before, so all lines before one have to be read.</summary>
    private static List<Place> Starts(string[] lines)
    {
        var starts = new List<Place>();
        var at = default(Place);
        foreach (var line in lines)
        {
            at.Generated = 0;
            starts.Add(at);
            foreach (var segment in line.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                Next(ref at, segment);
            }
        }

        return starts;
    }

    /// <returns>Whether the segment comes from a source file.</returns>
    private static bool Next(ref Place at, string segment)
    {
        const string digits = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        Span<int> numbers = stackalloc int[5];
        var (count, value, shift) = (0, 0, 0);
        foreach (var letter in segment)
        {
            // Five bits in each letter. The sixth tells that there is more, and the lowest bit of the number is its sign.
            var digit = digits.IndexOf(letter);
            value |= (digit & 31) << shift;
            shift += 5;
            if ((digit & 32) == 0)
            {
                numbers[count++] = (value & 1) == 0 ? value >> 1 : -(value >> 1);
                (value, shift) = (0, 0);
            }
        }

        at.Generated += numbers[0];
        at.Source += numbers[1];
        at.Line += numbers[2];
        at.Column += numbers[3];
        return count > 1;
    }

    private record struct Place(int Generated, int Source, int Line, int Column);
}
