namespace Pageside.Build;

/// <summary>
/// What packages get when they import a part of Node, such as <c>events</c>. It is in packages/client/node, and is only used when a
/// package has nothing for browsers and nobody has installed a package with the same name.
/// </summary>
internal static class NodeParts
{
    private const string Folder = "@pageside/client/node";

    /// <summary>Is after the path to a file that gives the part whose name comes next.</summary>
    private const string Mark = ".cjs?";

    /// <summary>These have a file each.</summary>
    private static readonly string[] s_files = ["assert", "buffer", "events", "path", "process", "stream", "url", "util"];

    /// <summary>These are in others.cjs.</summary>
    private static readonly string[] s_others =
    [
        "async_hooks", "console", "constants", "crypto", "diagnostics_channel", "module", "os", "perf_hooks", "querystring", "stream/web", "string_decoder",
        "timers", "tty", "util/types", "worker_threads",
    ];

    /// <summary>These need a server or files, so all they do is to say so when they are used.</summary>
    private static readonly string[] s_stubs =
    [
        "child_process", "cluster", "dgram", "dns", "dns/promises", "domain", "fs", "fs/promises", "http", "http2", "https", "inspector", "net", "punycode",
        "readline", "readline/promises", "repl", "sqlite", "stream/consumers", "stream/promises", "sys", "timers/promises", "tls", "trace_events", "v8", "vm",
        "wasi", "zlib",
    ];

    /// <summary>The file for each name, with and without <c>node:</c>.</summary>
    public static IReadOnlyDictionary<string, string> Files { get; } = Named(
    [
        .. s_files.Select(name => (name, $"{name}.cjs")), ("assert/strict", "assert.cjs"), ("path/posix", "path.cjs"), ("path/win32", "path.cjs"),
        .. s_others.Select(name => (name, $"others{Mark}{name.Replace('/', '.')}")),
    ]);

    /// <summary>The same for those that can't be used.</summary>
    public static IReadOnlyDictionary<string, string> Stubs { get; } = Named([.. s_stubs.Select(name => (name, $"missing{Mark}{name.Replace('/', '.')}"))]);

    private static Dictionary<string, string> Named(IReadOnlyList<(string Name, string File)> parts) =>
        parts.SelectMany(p => new[] { p.Name, $"node:{p.Name}" }.Select(name => (name, $"{Folder}/{p.File}"))).ToDictionary();

    /// <summary>The module for one of <see cref="Files"/> or <see cref="Stubs"/>, or nothing if it is a file as it is.</summary>
    public static string? Load(string path)
    {
        if (path.LastIndexOf(Mark, StringComparison.Ordinal) is not (> 0 and var at) || !path.Replace('\\', '/')[..at].Contains($"/{Folder}/", StringComparison.Ordinal))
        {
            return null;
        }

        var name = path[(at + Mark.Length)..].Replace('.', '/');
        return path[..at].EndsWith("others", StringComparison.Ordinal)
            ? $"module.exports = require('./others.cjs')['{name}']()"
            : $"module.exports = require('./missing.cjs')('{name}')";
    }
}
