using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Pageside.Engine;

namespace Pageside.Build;

/// <summary>
/// Translates the JSX of SolidJS, which has its own plugins to Babel. They run in Pageside's engine. That takes a while to start, so
/// what the files became is kept until the next time.
/// </summary>
/// <param name="tools">Has Babel.</param>
/// <param name="file">Where to keep what the files became.</param>
internal sealed class Babel(Tools tools, string file)
{
    private static readonly string[] s_sources = ["assert.js", "compiler.js", "path.js"];

    /// <summary>Is another one when the same file could become something else.</summary>
    private readonly string _id = $"{Path.GetFileName(tools.Folder)}-{Resources.Hash([.. s_sources.Select(s => $"tools/{s}")])}";

    private readonly ConcurrentDictionary<string, Translated> _files = new();
    private readonly SemaphoreSlim _onlyOne = new(1);
    private Dictionary<string, Translated>? _kept;
    private bool _hasNew;
    private JsEngine? _engine;

    /// <summary>Translates a file, or takes what it became the last time if it is the same.</summary>
    /// <param name="esbuild">Makes one file of Babel, the first time.</param>
    /// <param name="path">The path to the file.</param>
    /// <param name="name">What components in the file are known by.</param>
    /// <param name="source">What is in the file.</param>
    /// <param name="kind">One of the kinds in compiler.js.</param>
    public async Task<Compiled> CompileAsync(Esbuild esbuild, string path, string name, string source, string kind)
    {
        var key = $"{kind} {path}";
        if (_files.TryGetValue(key, out var known) && known.Source == source)
        {
            return known.Result;
        }

        await _onlyOne.WaitAsync();
        try
        {
            _kept ??= Read();
            if (_kept.TryGetValue(key, out known) && known.Source == source)
            {
                // It can have been changed and changed back.
                _hasNew |= _files.ContainsKey(key);
                _files[key] = known;
                return known.Result;
            }

            _engine ??= await StartAsync(esbuild);
            var result = Compile(_engine, path, name, source, kind);
            _files[key] = new(source, result);
            _hasNew = true;
            return result;
        }
        finally
        {
            _onlyOne.Release();
        }
    }

    /// <summary>Keeps what the files became. Files that haven't been used since the start are forgotten.</summary>
    public void Save()
    {
        if (_hasNew)
        {
            _hasNew = false;
            Files.Write(file, JsonSerializer.SerializeToUtf8Bytes(new Kept(_id, new(_files))));
        }
    }

    /// <summary>Starts it before there is something to translate, so that the first file that is saved doesn't have to wait.</summary>
    public async Task WarmUpAsync(Esbuild esbuild)
    {
        await _onlyOne.WaitAsync();
        try
        {
            if (_engine is null)
            {
                _engine = await StartAsync(esbuild);
                // .NET makes machine code of a function the first time that it runs.
                foreach (var kind in (string[])["solid-refresh-server", "solid-refresh-browser"])
                {
                    Compile(_engine, "a.tsx", "a.tsx", "export default (p: { a: string }) => <p class={p.a} onClick={() => 1}>{p.a}</p>", kind);
                }
            }
        }
        finally
        {
            _onlyOne.Release();
        }
    }

    private static Compiled Compile(JsEngine engine, string path, string name, string source, string kind) =>
        JsonSerializer.Deserialize<Compiled>((string)engine.Invoke("compile", source, path.Replace('\\', '/'), name, kind)!, JsonSerializerOptions.Web)!;

    private Dictionary<string, Translated> Read()
    {
        try
        {
            return File.Exists(file) && JsonSerializer.Deserialize<Kept>(File.ReadAllBytes(file)) is { } kept && kept.Id == _id ? kept.Files : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task<JsEngine> StartAsync(Esbuild esbuild)
    {
        var folder = Path.Combine(tools.Folder, _id);
        var code = Path.Combine(folder, $"{ServerScript.EngineId}.bin");
        if (!File.Exists(code))
        {
            foreach (var source in s_sources)
            {
                Files.Update(Path.Combine(folder, source), Resources.Read($"tools/{source}"));
            }

            var result = await esbuild.BuildAsync(
                folder,
                [("bundle", "./compiler.js")],
                [
                    "--minify", "--format=iife", "--platform=browser", "--alias:assert=./assert.js", "--alias:path=./path.js",
                    "--define:process.env.NODE_ENV=\"production\"", "--define:global=globalThis",
                ],
                []);
            Files.Write(code, ServerScript.Compile("compiler.js", Encoding.UTF8.GetString(result.Files["bundle.js"])));
        }

        var engine = new JsEngine();
        engine.Execute("""
            globalThis.process = { env: {}, argv: [], versions: {}, platform: 'linux', cwd: () => '/' }
            globalThis.console = { log() {}, info() {}, debug() {}, warn() {}, error() {} }
            """);
        engine.Execute(Script.Load(await File.ReadAllBytesAsync(code)));
        return engine;
    }

    /// <param name="Code">What the file became.</param>
    /// <param name="Map">Tells where the code comes from.</param>
    /// <param name="Error">What is wrong in the file, if it isn't right.</param>
    /// <param name="Line">Where the error is, from 1.</param>
    /// <param name="Column">Where the error is, from 0.</param>
    public sealed record Compiled(string? Code, string? Map, string? Error, int Line, int Column);

    private sealed record Translated(string Source, Compiled Result);

    private sealed record Kept(string Id, Dictionary<string, Translated> Files);
}
