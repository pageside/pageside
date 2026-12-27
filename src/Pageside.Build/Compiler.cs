using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.ClearScript.V8;

namespace Pageside.Build;

/// <summary>Runs Babel in V8, for what esbuild can't do: SolidJS, and pages in React that keep their state when they are saved.</summary>
internal sealed class Compiler(Tools tools, Esbuild esbuild) : IDisposable
{
    private readonly ConcurrentDictionary<(string File, string Kind), (string Source, Compiled Result)> _known = new();
    private readonly SemaphoreSlim _onlyOne = new(1);
    private V8ScriptEngine? _engine;

    /// <summary>Has to be called before the first file.</summary>
    public async Task StartAsync()
    {
        _engine ??= await JavaScript.StartAsync(esbuild, "compiler", tools.Folder);
    }

    /// <summary>Translates a file, or takes what it became the last time if it is the same.</summary>
    /// <param name="file">The path to the file.</param>
    /// <param name="name">What components in the file are known by.</param>
    /// <param name="source">What is in the file.</param>
    /// <param name="kind">One of the kinds in compiler.js.</param>
    public async Task<Compiled> CompileAsync(string file, string name, string source, string kind)
    {
        if (_known.TryGetValue((file, kind), out var known) && known.Source == source)
        {
            return known.Result;
        }

        await _onlyOne.WaitAsync();
        try
        {
            var result = JsonSerializer.Deserialize<Compiled>((string)_engine!.Invoke("compile", source, file.Replace('\\', '/'), name, kind), JsonSerializerOptions.Web)!;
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
}
