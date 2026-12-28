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
        Retry(() => File.Move(unfinished, path, overwrite: true));
    }

    /// <summary>Opens a file that another program can be putting there again.</summary>
    public static FileStream Open(string path)
    {
        FileStream? file = null;
        Retry(() => file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), isOnlyOnWindows: false);
        return file!;
    }

    /// <summary>
    /// The path to a folder without links in it, so that a file only has one path. On a Mac, /tmp is a link, and a home
    /// folder can be one.
    /// </summary>
    public static string WithoutLinks(string folder)
    {
        if (Path.GetDirectoryName(folder) is not { } parent)
        {
            return folder;
        }

        var path = Path.Combine(WithoutLinks(parent), Path.GetFileName(folder));
        return Directory.ResolveLinkTarget(path, returnFinalTarget: true) is { } target ? WithoutLinks(target.FullName) : path;
    }

    /// <summary>Puts a folder where another one may be already.</summary>
    public static void Replace(string folder, string with)
    {
        DeleteFolder(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        Retry(() => Directory.Move(with, folder));
    }

    public static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Retry(() => Directory.Delete(folder, recursive: true));
        }
    }

    /// <summary>
    /// Windows can't move or remove a file that is open, and a virus scanner opens the ones that are new for a moment. Opening one that
    /// somebody has locked doesn't work on other systems either.
    /// </summary>
    private static void Retry(Action change, bool isOnlyOnWindows = true)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                change();
                return;
            }
            catch (Exception e) when ((OperatingSystem.IsWindows() || !isOnlyOnWindows) && attempt < 100 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(Math.Min(attempt * 10, 200));
            }
        }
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
