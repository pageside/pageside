using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using Pageside.Engine;

namespace Pageside.Build;

/// <summary>JavaScript for the server, and the .NET code that it becomes the first time it is needed.</summary>
/// <param name="name">What errors say that they come from.</param>
/// <param name="source">The JavaScript.</param>
/// <param name="code">Gets the .NET code, if it can be kept somewhere.</param>
internal sealed class ServerScript(string name, string source, Func<Script>? code = null)
{
    private readonly Lazy<Script> _code = new(code ?? (() => Script.Load(Compile(name, source))));

    public string Name => name;

    public string Source => source;

    /// <summary>Tells where a place in <see cref="Source"/> comes from. Only there during development.</summary>
    public byte[]? Map { get; init; }

    public Script Code => _code.Value;

    /// <summary>Is another one for each version of the engine, since only the one that made the code can run it.</summary>
    public static string EngineId { get; } = $"{typeof(Script).Assembly.ManifestModule.ModuleVersionId:N}";

    /// <summary>
    /// Reads .NET code that was saved in a file. An app that is published with PublishReadyToRun has machine code in it too. .NET only uses
    /// that when it reads the file itself, and then nobody can change the file on Windows until the app has stopped.
    /// </summary>
    public static Script Load(string file)
    {
        using (var image = new PEReader(File.OpenRead(file)))
        {
            if (image.PEHeaders.CorHeader is not { ManagedNativeHeaderDirectory.Size: > 0 })
            {
                return Script.Load(File.ReadAllBytes(file));
            }
        }

        return Script.Load(new AssemblyLoadContext(Path.GetFileName(file)).LoadFromAssemblyPath(Path.GetFullPath(file)));
    }

    public static byte[] Compile(string name, string source) => Script.Compile(source, name, hasGlobals: false);

    /// <summary>Keeps the code in a folder until the next time that the app starts, since it takes long to make it of what is large.</summary>
    public static byte[] Compile(string name, string source, string folder)
    {
        var kept = Path.GetFileNameWithoutExtension(name);
        var file = Path.Combine(folder, $"{kept}.{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(EngineId + source)))[..16]}.bin");
        if (File.Exists(file))
        {
            return File.ReadAllBytes(file);
        }

        var code = Compile(name, source);
        foreach (var old in Directory.GetFiles(folder, $"{kept}.*.bin"))
        {
            try
            {
                File.Delete(old);
            }
            catch (IOException)
            {
                // Another app that uses the same folder reads it now. It is taken away the next time.
            }
        }

        Files.Write(file, code);
        return code;
    }
}
