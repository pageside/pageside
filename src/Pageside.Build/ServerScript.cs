using Pageside.Engine;

namespace Pageside.Build;

/// <summary>JavaScript for the server, and the .NET code that it becomes the first time it is needed.</summary>
/// <param name="name">What errors say that they come from.</param>
/// <param name="source">The JavaScript.</param>
/// <param name="code">Gets the .NET code, if it can be kept somewhere.</param>
internal sealed class ServerScript(string name, string source, Func<byte[]>? code = null)
{
    private readonly Lazy<Script> _code = new(() => Script.Load(code is null ? Compile(name, source) : code()));

    public string Name => name;

    public string Source => source;

    /// <summary>Tells where a place in <see cref="Source"/> comes from. Only there during development.</summary>
    public byte[]? Map { get; init; }

    public Script Code => _code.Value;

    /// <summary>Is another one for each version of the engine, since only the one that made the code can run it.</summary>
    public static string EngineId { get; } = $"{typeof(Script).Assembly.ManifestModule.ModuleVersionId:N}";

    public static byte[] Compile(string name, string source) => Script.Compile(source, name, hasGlobals: false);
}
