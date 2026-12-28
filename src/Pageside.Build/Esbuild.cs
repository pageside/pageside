using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace Pageside.Build;

/// <summary>What esbuild asks about while it builds.</summary>
/// <param name="Command">on-resolve asks what an import is, and on-load what is in a file.</param>
/// <param name="Filter">A regular expression for the paths that it asks about.</param>
/// <param name="Namespace">Where the paths are, or nothing for all.</param>
/// <param name="Answer">Is given what esbuild knows. An empty answer lets esbuild decide.</param>
internal sealed record Hook(string Command, string Filter, string Namespace, Func<Dictionary<string, object?>, Task<Dictionary<string, object?>>> Answer);

/// <param name="Files">The files by their names.</param>
/// <param name="About">What esbuild says about how the files belong together.</param>
internal sealed record Bundle(Dictionary<string, byte[]> Files, JsonObject About);

/// <summary>
/// Runs esbuild and talks to it as its package for Node does: over its input and output, with messages in a binary format.
/// The format can change with each version, so the version is exact in tools/package.json.
/// </summary>
internal sealed class Esbuild : IDisposable
{
    /// <summary>What a hook gives esbuild along with a question of its own.</summary>
    private const int Resolving = 1;

    private readonly Process _process;
    private readonly Lock _writing = new();
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<Dictionary<string, object?>>> _waiting = new();
    private readonly ConcurrentDictionary<int, IReadOnlyList<Hook>> _hooks = new();
    private uint _requests;
    private int _builds;
    private volatile bool _hasStopped;

    /// <summary>Whether it can't be used any longer.</summary>
    public bool HasStopped => _hasStopped;

    public Esbuild(string path, string version)
    {
        _process = Process.Start(new ProcessStartInfo(path, [$"--service={version}", "--ping"])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        })!;
        _ = Task.Factory.StartNew(Read, TaskCreationOptions.LongRunning);
    }

    /// <param name="folder">Where the paths start.</param>
    /// <param name="entries">The names of the files to make, without extensions, and what is in them.</param>
    /// <param name="flags">As on the command line.</param>
    /// <param name="hooks">What to ask about.</param>
    /// <exception cref="ClientBuildException">There is something wrong in the files.</exception>
    public async Task<Bundle> BuildAsync(
        string folder, IEnumerable<(string Name, string Path)> entries, IEnumerable<string> flags, IReadOnlyList<Hook> hooks)
    {
        const string output = "output";
        var key = Interlocked.Increment(ref _builds);
        _hooks[key] = hooks;
        try
        {
            object[] Asks(string command) =>
                [.. hooks.Index().Where(h => h.Item.Command == command).Select(h => Map(("id", h.Index), ("filter", h.Item.Filter), ("namespace", h.Item.Namespace)))];
            var result = await RequestAsync(Map(
                ("command", "build"),
                ("key", key),
                ("entries", entries.Select(e => (object)new object[] { e.Name, e.Path }).ToArray()),
                ("flags", (string[])["--bundle", "--metafile", "--log-level=silent", "--log-limit=0", "--charset=utf8", $"--outdir={output}", .. flags]),
                ("write", false),
                ("stdinContents", null),
                ("stdinResolveDir", null),
                ("absWorkingDir", folder),
                ("nodePaths", Array.Empty<object>()),
                ("context", false),
                ("plugins", new object[]
                {
                    Map(("name", "pageside"), ("onStart", false), ("onEnd", false), ("onResolve", Asks("on-resolve")), ("onLoad", Asks("on-load"))),
                })));
            await ThrowOnErrorsAsync(result);

            var directory = Path.Combine(Files.WithoutLinks(folder), output);
            return new(
                ((object?[])result["outputFiles"]!).Cast<Dictionary<string, object?>>()
                    .ToDictionary(f => Path.GetRelativePath(directory, (string)f["path"]!).Replace('\\', '/'), f => (byte[])f["contents"]!),
                WithoutFolder(JsonNode.Parse((byte[])result["metafile"]!)!.AsObject(), $"{output}/"));
        }
        finally
        {
            _hooks.TryRemove(key, out _);
        }
    }

    /// <summary>Finds out which file an import is. Can only be used while a hook is answering.</summary>
    /// <param name="request">What the hook was asked.</param>
    /// <returns>The path to the file, or nothing if there is none.</returns>
    public async Task<string?> ResolveAsync(Dictionary<string, object?> request)
    {
        var result = await RequestAsync(Map(
            ("command", "resolve"),
            ("key", request["key"]),
            ("pluginName", "pageside"),
            ("path", request["path"]),
            ("importer", request["importer"]),
            ("namespace", request["namespace"]),
            ("resolveDir", request["resolveDir"]),
            ("kind", request["kind"]),
            ("pluginData", Resolving)));
        return result["errors"] is object[] { Length: > 0 } || result["namespace"] is not "file" ? null : (string)result["path"]!;
    }

    /// <summary>Changes a file on its own, for example to make it smaller.</summary>
    public async Task<byte[]> TransformAsync(byte[] content, params string[] flags)
    {
        var result = await RequestAsync(Map(("command", "transform"), ("flags", (string[])["--log-level=silent", "--charset=utf8", .. flags]), ("inputFS", false), ("input", content)));
        await ThrowOnErrorsAsync(result);
        return Encoding.UTF8.GetBytes((string)result["code"]!);
    }

    /// <summary>An answer to on-load with what is wrong in the file.</summary>
    public static Dictionary<string, object?> Error(string text, string file, int line, int column, string lineText) => Error(text, Map(
        ("file", file), ("namespace", ""), ("line", line), ("column", column), ("length", 0), ("lineText", lineText), ("suggestion", "")));

    /// <summary>An answer to on-resolve with what is wrong with an import. esbuild knows where that is.</summary>
    public static Dictionary<string, object?> Error(string text) => Error(text, location: null);

    private static Dictionary<string, object?> Error(string text, Dictionary<string, object?>? location) => Map(("errors", new object[]
    {
        Map(("id", ""), ("pluginName", ""), ("text", text), ("notes", Array.Empty<object>()), ("detail", -1), ("location", location)),
    }));

    /// <summary>Stops the build with errors from <see cref="Error"/>, written in the same way as those that esbuild finds.</summary>
    public Task ThrowAsync(IEnumerable<Dictionary<string, object?>> errors) =>
        ThrowOnErrorsAsync(Map(("errors", errors.SelectMany(e => (object[])e["errors"]!).ToArray())));

    public static Dictionary<string, object?> Map(params (string Key, object? Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    private static JsonObject WithoutFolder(JsonObject about, string folder)
    {
        about["outputs"] = new JsonObject(about["outputs"]!.AsObject().Select(o =>
        {
            var output = o.Value!.DeepClone();
            foreach (var import in output["imports"]!.AsArray().Where(i => i!["external"] is null))
            {
                import!["path"] = ((string)import["path"]!)[folder.Length..];
            }

            if (output["cssBundle"] is { } css)
            {
                output["cssBundle"] = ((string)css!)[folder.Length..];
            }

            return KeyValuePair.Create(o.Key[folder.Length..], (JsonNode?)output);
        }));
        return about;
    }

    private async Task ThrowOnErrorsAsync(Dictionary<string, object?> result)
    {
        if (result["errors"] is object[] { Length: > 0 } errors)
        {
            foreach (Dictionary<string, object?> error in errors)
            {
                // Nobody has to know that esbuild asked Pageside about the file.
                error["pluginName"] = "";
                error["notes"] = ((object[])error["notes"]!).Where(n => !((string)((Dictionary<string, object?>)n)["text"]!).StartsWith("The plugin", StringComparison.Ordinal)).ToArray();
                if (error["location"] is Dictionary<string, object?> place)
                {
                    // A file can be in the build twice, and then one of them has something after its name.
                    place["file"] = ((string)place["file"]!).Split('?')[0];
                }
            }

            var formatted = await RequestAsync(Map(("command", "format-msgs"), ("messages", errors), ("isWarning", false)));
            throw new ClientBuildException(string.Concat((object[])formatted["messages"]!).Trim())
            {
                ForMSBuild = string.Join('\n', errors.Cast<Dictionary<string, object?>>().Select(ForMSBuild)),
            };
        }
    }

    private static string ForMSBuild(Dictionary<string, object?> error) =>
        $"{(error["location"] is Dictionary<string, object?> place ? $"{place["file"]}({place["line"]},{(int)place["column"]! + 1})" : "Pageside ")}: error : {error["text"]}";

    private Task<Dictionary<string, object?>> RequestAsync(Dictionary<string, object?> request)
    {
        var id = Interlocked.Increment(ref _requests);
        var answer = _waiting[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_hasStopped)
        {
            answer.TrySetException(new ClientBuildException("esbuild has stopped."));
        }
        else
        {
            Write(id, isRequest: true, request);
        }

        return answer.Task;
    }

    private void Write(uint id, bool isRequest, object value)
    {
        using var packet = new MemoryStream();
        using var writer = new BinaryWriter(packet, Encoding.UTF8);
        writer.Write(0);
        writer.Write((id << 1) | (isRequest ? 0u : 1u));
        Write(writer, value);
        var bytes = packet.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(bytes, bytes.Length - 4);
        lock (_writing)
        {
            var input = _process.StandardInput.BaseStream;
            input.Write(bytes);
            input.Flush();
        }
    }

    private static void Write(BinaryWriter writer, object? value)
    {
        void WriteBytes(byte[] bytes)
        {
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        switch (value)
        {
            case null:
                writer.Write((byte)0);
                break;
            case bool flag:
                writer.Write((byte)1);
                writer.Write(flag);
                break;
            case int number:
                writer.Write((byte)2);
                writer.Write(number);
                break;
            case string text:
                writer.Write((byte)3);
                WriteBytes(Encoding.UTF8.GetBytes(text));
                break;
            case byte[] bytes:
                writer.Write((byte)4);
                WriteBytes(bytes);
                break;
            case object?[] list:
                writer.Write((byte)5);
                writer.Write(list.Length);
                foreach (var item in list)
                {
                    Write(writer, item);
                }

                break;
            case Dictionary<string, object?> map:
                writer.Write((byte)6);
                writer.Write(map.Count);
                foreach (var (key, item) in map)
                {
                    WriteBytes(Encoding.UTF8.GetBytes(key));
                    Write(writer, item);
                }

                break;
            default:
                throw new ArgumentException($"esbuild has nothing like {value.GetType()}.");
        }
    }

    private void Read()
    {
        try
        {
            using var reader = new BinaryReader(_process.StandardOutput.BaseStream);
            // The first message is the version, which esbuild has compared already.
            reader.ReadBytes(reader.ReadInt32());
            while (true)
            {
                using var packet = new BinaryReader(new MemoryStream(reader.ReadBytes(reader.ReadInt32())));
                var id = packet.ReadUInt32();
                var value = (Dictionary<string, object?>)ReadValue(packet)!;
                if ((id & 1) == 0)
                {
                    _ = Task.Run(async () => Write(id >> 1, isRequest: false, await AnswerAsync(value)));
                }
                else if (_waiting.TryRemove(id >> 1, out var answer))
                {
                    if (value.GetValueOrDefault("error") is string error)
                    {
                        answer.SetException(new ClientBuildException(error));
                    }
                    else
                    {
                        answer.SetResult(value);
                    }
                }
            }
        }
        catch (Exception e)
        {
            _hasStopped = true;
            foreach (var answer in _waiting.Values)
            {
                answer.TrySetException(new ClientBuildException($"esbuild has stopped. {e.Message}"));
            }
        }
    }

    private async Task<Dictionary<string, object?>> AnswerAsync(Dictionary<string, object?> request)
    {
        if (request["command"] is "ping" || !_hooks.TryGetValue((int)request["key"]!, out var hooks))
        {
            return [];
        }

        if (request["command"] is "on-start")
        {
            return Map(("errors", Array.Empty<object>()), ("warnings", Array.Empty<object>()));
        }

        // Otherwise the hook would ask itself, for ever.
        if (request["command"] is "on-resolve" && request.GetValueOrDefault("pluginData") is Resolving)
        {
            return [];
        }

        foreach (int id in (object[])request["ids"]!)
        {
            Dictionary<string, object?> answer;
            try
            {
                answer = await hooks[id].Answer(request);
            }
            catch (Exception e)
            {
                answer = Error(e.Message, (string)request["path"]!, 0, 0, "");
            }

            if (answer.Count > 0)
            {
                answer["id"] = id;
                return answer;
            }
        }

        return [];
    }

    private static object? ReadValue(BinaryReader reader)
    {
        byte[] ReadBytes() => reader.ReadBytes(reader.ReadInt32());
        switch (reader.ReadByte())
        {
            case 0:
                return null;
            case 1:
                return reader.ReadBoolean();
            case 2:
                return reader.ReadInt32();
            case 3:
                return Encoding.UTF8.GetString(ReadBytes());
            case 4:
                return ReadBytes();
            case 5:
                var list = new object?[reader.ReadInt32()];
                for (var i = 0; i < list.Length; i++)
                {
                    list[i] = ReadValue(reader);
                }

                return list;
            case 6:
                var map = new Dictionary<string, object?>();
                for (var count = reader.ReadInt32(); count > 0; count--)
                {
                    var key = Encoding.UTF8.GetString(ReadBytes());
                    map[key] = ReadValue(reader);
                }

                return map;
            default:
                throw new IOException("esbuild answered with something that Pageside can't read.");
        }
    }

    public void Dispose()
    {
        try
        {
            _process.Kill();
        }
        catch (InvalidOperationException)
        {
            // It has stopped already.
        }

        _process.Dispose();
    }
}
