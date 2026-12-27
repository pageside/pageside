using System.Text;

namespace Pageside.Build;

/// <summary>Writes files that other programs can be reading at the same time.</summary>
internal static class Files
{
    public static void Write(string path, byte[] content)
    {
        // It gets its name when all of it is there.
        var unfinished = $"{path}.{Guid.NewGuid():N}";
        File.WriteAllBytes(unfinished, content);
        File.Move(unfinished, path, overwrite: true);
    }

    /// <summary>Leaves the file alone when it already is what it should be.</summary>
    public static void Update(string path, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Write(path, bytes);
        }
    }
}
