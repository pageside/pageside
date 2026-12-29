namespace Pageside;

/// <summary>Puts the files for the browser in a folder that has them from all versions of the app.</summary>
internal static class SharedFiles
{
    /// <param name="directory">The folder.</param>
    /// <param name="assets">What is in the app itself.</param>
    /// <param name="build">The folder with the client build, if there is one.</param>
    public static void Add(string directory, IEnumerable<PageAsset> assets, string? build)
    {
        Directory.CreateDirectory(directory);
        foreach (var asset in assets)
        {
            Add(Path.Combine(directory, asset.File), path => File.WriteAllBytes(path, asset.Content));
            foreach (var compression in Compression.All)
            {
                Add(Path.Combine(directory, asset.File + compression.Extension), path => File.WriteAllBytes(path, asset.Compressed(compression)));
            }
        }

        foreach (var file in build is null ? [] : Directory.EnumerateFiles(build, "*", SearchOption.AllDirectories))
        {
            Add(Path.Combine(directory, Path.GetRelativePath(build!, file)), path => File.Copy(file, path));
        }
    }

    private static void Add(string path, Action<string> write)
    {
        if (File.Exists(path))
        {
            return;
        }

        // Other servers use the folder at the same time, so the file gets its name when all of it is there.
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var unfinished = $"{path}.{Guid.NewGuid():N}";
        write(unfinished);
        try
        {
            File.Move(unfinished, path);
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another server was first with the same file.
            File.Delete(unfinished);
        }
    }
}
