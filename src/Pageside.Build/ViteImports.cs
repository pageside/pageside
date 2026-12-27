using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>What Vite adds to JavaScript, for code that uses it: import.meta.glob and import.meta.env.</summary>
internal static partial class ViteImports
{
    /// <summary>Replaces import.meta.glob('./pages/*.tsx') with an object that has an import for each of the files.</summary>
    /// <param name="source">The code.</param>
    /// <param name="path">The file with the code.</param>
    /// <param name="root">The folder of the app, which patterns that start with / are in.</param>
    /// <param name="uses">Is told which folders the files are in, since there can be new ones.</param>
    public static string ExpandGlobs(string source, string path, string root, Action<string> uses)
    {
        if (!source.Contains("import.meta.glob", StringComparison.Ordinal))
        {
            return source;
        }

        var imports = new StringBuilder();
        var count = 0;
        var code = GlobCall().Replace(source, call =>
        {
            var options = call.Groups["options"].Value;
            var isEager = Eager().IsMatch(options);
            var name = Import().Match(options) is { Success: true } import ? import.Groups[1].Value : null;
            var query = Query().Match(options) is { Success: true } match ? $"?{match.Groups[1].Value.TrimStart('?')}" : "";

            var patterns = Text().Matches(call.Groups["patterns"].Value).Select(t => t.Groups[1].Value).ToLookup(p => p.StartsWith('!'), p => p.TrimStart('!'));
            var from = Path.GetDirectoryName(path)!;
            IEnumerable<string> Find(string pattern)
            {
                var (folder, matches) = pattern.StartsWith('/') ? Glob.Find(root, pattern[1..]) : Glob.Find(from, pattern);
                var files = matches.ToList();
                foreach (var used in files.Select(f => Path.GetDirectoryName(f)!).Prepend(folder).Distinct())
                {
                    uses(used);
                }

                return files;
            }

            // The same address as in the pattern, as Vite has it.
            string AddressOf(string file, string pattern) => pattern.StartsWith('/')
                ? $"/{Path.GetRelativePath(root, file).Replace('\\', '/')}"
                : Path.GetRelativePath(from, file).Replace('\\', '/') is var relative && relative.StartsWith("../", StringComparison.Ordinal) ? relative : $"./{relative}";
            var left = patterns[true].SelectMany(Find).ToHashSet();
            var found = patterns[false].SelectMany(p => Find(p).Select(f => (File: f, Address: AddressOf(f, p))))
                .Where(f => f.File != path && !left.Contains(f.File)).DistinctBy(f => f.Address).OrderBy(f => f.Address, StringComparer.Ordinal);

            var members = found.Select(f =>
            {
                var (key, target) = (JsonSerializer.Serialize(f.Address), JsonSerializer.Serialize(f.File.Replace('\\', '/') + query));
                if (!isEager)
                {
                    return $"{key}: () => import({target}){(name is null or "*" ? "" : $".then(m => m[{JsonSerializer.Serialize(name)}])")}";
                }

                var variable = $"$glob{count++}$";
                imports.Append($"\nimport {(name is null or "*" ? $"* as {variable}" : $"{{ {name} as {variable} }}")} from {target}");
                return $"{key}: {variable}";
            });
            // The lines below stay where they were.
            return $"({{ {string.Join(", ", members)} }}){new string('\n', call.Value.Count(c => c == '\n'))}";
        });
        return code + imports;
    }

    /// <summary>The flags to esbuild for import.meta.env. The values that start with VITE_ in .env are in it too.</summary>
    public static IEnumerable<string> EnvironmentFlags(string root, bool isDevelopment, bool isServer)
    {
        var mode = isDevelopment ? "development" : "production";
        var values = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var file in (string[])[".env", ".env.local", $".env.{mode}", $".env.{mode}.local"])
        {
            foreach (var line in Path.Combine(root, file) is var path && File.Exists(path) ? File.ReadAllLines(path) : [])
            {
                if (EnvironmentLine().Match(line) is { Success: true } setting)
                {
                    values[setting.Groups[1].Value] = setting.Groups.Values.Skip(2).First(g => g.Success).Value;
                }
            }
        }

        foreach (System.Collections.DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            if (EnvironmentName().IsMatch((string)variable.Key))
            {
                values[(string)variable.Key] = (string?)variable.Value ?? "";
            }
        }

        (values["BASE_URL"], values["DEV"], values["MODE"], values["PROD"], values["SSR"]) = ("/", isDevelopment, mode, !isDevelopment, isServer);
        // One by one, so that what isn't used can be left out.
        return values.Select(v => $"--define:import.meta.env.{v.Key}={JsonSerializer.Serialize(v.Value)}").Append($"--define:import.meta.env={JsonSerializer.Serialize(values)}");
    }

    [GeneratedRegex("""import\.meta\.glob\s*(?:<[^()]*>)?\(\s*(?<patterns>(?<text>'[^'\n]*'|"[^"\n]*"|`[^`$]*`)|\[(?:\s*(?:'[^'\n]*'|"[^"\n]*"|`[^`$]*`)\s*,?)*\s*\])\s*(?:,\s*(?<options>\{[^{}]*\})\s*)?,?\s*\)""")]
    private static partial Regex GlobCall();

    [GeneratedRegex("""["'`]([^"'`]*)["'`]""")]
    private static partial Regex Text();

    [GeneratedRegex(@"\beager\s*:\s*true\b")]
    private static partial Regex Eager();

    [GeneratedRegex("""\bimport\s*:\s*["'`]([^"'`]+)["'`]""")]
    private static partial Regex Import();

    [GeneratedRegex("""\bquery\s*:\s*["'`]([^"'`]+)["'`]""")]
    private static partial Regex Query();

    [GeneratedRegex(@"^VITE_\w+$")]
    private static partial Regex EnvironmentName();

    [GeneratedRegex("""^\s*(?:export\s+)?(VITE_\w+)\s*=\s*(?:"([^"]*)"|'([^']*)'|`([^`]*)`|([^#]*?))\s*(?:#.*)?$""")]
    private static partial Regex EnvironmentLine();
}
