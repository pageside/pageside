using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.ClearScript.V8;

namespace Pageside.Build;

/// <summary>
/// Runs Babel in V8, for what esbuild can't do: SolidJS, pages in React that keep their state when they are saved, and questions about
/// what is in a file.
/// </summary>
internal sealed class Compiler(Tools tools, Esbuild esbuild) : IDisposable
{
    private readonly ConcurrentDictionary<(string File, string Kind), (string Source, object Result)> _known = new();
    private readonly SemaphoreSlim _onlyOne = new(1);
    private V8ScriptEngine? _engine;

    /// <summary>Has to be called before the first file.</summary>
    public async Task StartAsync()
    {
        if (_engine is not null)
        {
            return;
        }

        string[] sources = ["assert.js", "compiler.js", "path.js"];
        var folder = Path.Combine(tools.Folder, Resources.Hash([.. sources.Select(s => $"tools/{s}")]));
        var bundle = Path.Combine(folder, "bundle.js");
        if (!File.Exists(bundle))
        {
            foreach (var source in sources)
            {
                Files.Update(Path.Combine(folder, source), Resources.Read($"tools/{source}"));
            }

            var result = await esbuild.BuildAsync(
                folder,
                [("bundle", "./compiler.js")],
                [
                    "--minify", "--format=iife", "--platform=browser", "--alias:assert=./assert.js", "--alias:path=./path.js",
                    // It is only for shorter names of the hooks, and emitFullSignatures turns that off.
                    "--external:crypto",
                    "--define:process.env.NODE_ENV=\"production\"", "--define:global=globalThis",
                ],
                []);
            Files.Write(bundle, result.Files["bundle.js"]);
        }

        var engine = new V8ScriptEngine();
        engine.Execute("""
            globalThis.process = { env: {}, argv: [], versions: {}, platform: 'linux', cwd: () => '/' }
            globalThis.console = { log() {}, info() {}, debug() {}, warn() {}, error() {} }
            """);
        engine.Execute("compiler.js", await File.ReadAllTextAsync(bundle));
        _engine = engine;
    }

    /// <summary>Translates a file, or takes what it became the last time if it is the same.</summary>
    /// <param name="file">The path to the file.</param>
    /// <param name="name">What components in the file are known by.</param>
    /// <param name="source">What is in the file.</param>
    /// <param name="kind">One of the kinds in compiler.js.</param>
    public Task<Compiled> CompileAsync(string file, string name, string source, string kind) =>
        AskAsync<Compiled>(file, source, kind, engine => engine.Invoke("compile", source, file.Replace('\\', '/'), name, kind));

    /// <summary>The names that a file exports, besides types. The file has to be right.</summary>
    public Task<string[]> ExportsOfAsync(string file, string source) =>
        AskAsync<string[]>(file, source, "exports", engine => engine.Invoke("exportsOf", source, file.Replace('\\', '/')));

    /// <summary>Finds what does nothing in a file that only runs on the server, such as onClick. The file has to be right.</summary>
    public Task<Dead[]> FindDeadAsync(string file, string source) =>
        AskAsync<Dead[]>(file, source, "dead", engine => engine.Invoke("findDead", source, file.Replace('\\', '/')));

    private async Task<T> AskAsync<T>(string file, string source, string kind, Func<V8ScriptEngine, object> ask) where T : class
    {
        if (_known.TryGetValue((file, kind), out var known) && known.Source == source)
        {
            return (T)known.Result;
        }

        await _onlyOne.WaitAsync();
        try
        {
            var result = JsonSerializer.Deserialize<T>((string)ask(_engine!), JsonSerializerOptions.Web)!;
            _known[(file, kind)] = (source, result);
            return result;
        }
        finally
        {
            _onlyOne.Release();
        }
    }

    public void Dispose() => _engine?.Dispose();

    /// <param name="Code">What the file became.</param>
    /// <param name="Map">Tells where the code comes from.</param>
    /// <param name="Error">What is wrong in the file, if it isn't right.</param>
    /// <param name="Line">Where the error is, from 1.</param>
    /// <param name="Column">Where the error is, from 0.</param>
    public sealed record Compiled(string? Code, string? Map, string? Error, int Line, int Column);

    /// <summary>Something that only does anything in the browser.</summary>
    /// <param name="Name">What it is.</param>
    /// <param name="Line">Where it is, from 1.</param>
    /// <param name="Column">Where it is, from 0.</param>
    public sealed record Dead(string Name, int Line, int Column);
}
