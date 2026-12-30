using Pageside.Build;

namespace Pageside.Tests;

/// <summary>An app in a folder of its own, which is there as long as the test runs.</summary>
public abstract class SmallApp : IDisposable
{
    /// <param name="packages">The folder that has its package.json and package-lock.json.</param>
    protected SmallApp(string packages)
    {
        foreach (var file in (string[])["package.json", "package-lock.json"])
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, packages, file), Path.Combine(App, file));
        }
    }

    protected string App { get; } = Directory.CreateTempSubdirectory("pageside-").FullName;

    public void Dispose()
    {
        Files.DeleteFolder(App);
        GC.SuppressFinalize(this);
    }

    protected void Write(string file, string content)
    {
        var path = Path.Combine(App, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
