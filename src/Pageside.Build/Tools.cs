using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Pageside.Build;

/// <summary>
/// The programs that Pageside builds with. They are downloaded the first time, and kept for all apps of the user. Which versions
/// they have, and their hashes, are in tools/package-lock.json.
/// </summary>
internal sealed class Tools
{
    private Tools(string folder) => Folder = folder;

    public string Esbuild => Program("@esbuild", OperatingSystem.IsWindows() ? "esbuild.exe" : "bin/esbuild");

    public static string EsbuildVersion { get; } =
        (string)JsonNode.Parse(Resources.Read("tools/package.json"))!["optionalDependencies"]!["@esbuild/linux-x64"]!;

    public string TypeScript => Program("@typescript", OperatingSystem.IsWindows() ? "lib/tsc.exe" : "lib/tsc", "typescript-");

    /// <summary>Has the npm packages among them in node_modules.</summary>
    public string Folder { get; }

    public static async Task<Tools> GetAsync()
    {
        var folder = Path.Combine(Registry.CacheFolder, "tools", Resources.Hash("tools/package-lock.json"));
        Files.Update(Path.Combine(folder, "package.json"), Resources.Read("tools/package.json"));
        Files.Update(Path.Combine(folder, "package-lock.json"), Resources.Read("tools/package-lock.json"));
        await new PackageInstaller(folder).InstallAsync(isLocked: true);
        return new(folder);
    }

    private string Program(string scope, string path, string prefix = "") =>
        Path.Combine(Folder, "node_modules", scope, $"{prefix}{Platform.System}-{Platform.Processor}", path);
}

/// <summary>Files that are in the assembly.</summary>
internal static class Resources
{
    public static IEnumerable<string> Names(string folder) =>
        typeof(Resources).Assembly.GetManifestResourceNames().Select(n => n.Replace('\\', '/')).Where(n => n.StartsWith($"{folder}/", StringComparison.Ordinal));

    public static string Read(string name)
    {
        var assembly = typeof(Resources).Assembly;
        using var reader = new StreamReader(assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().First(n => n.Replace('\\', '/') == name))!);
        return reader.ReadToEnd();
    }

    /// <summary>Is another one when any of the files has changed.</summary>
    public static string Hash(params string[] names) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(names.Select(Read)))))[..12];
}
