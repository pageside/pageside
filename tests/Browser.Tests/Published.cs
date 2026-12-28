using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pageside.Build;

namespace Browser.Tests;

/// <summary>The sample app with React or Preact, with its pages as they are when it is published.</summary>
internal sealed class Published<T>(string folder, Action<IServiceCollection>? configure = null) : WebApplicationFactory<T> where T : class
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Production).UseContentRoot(folder);
        if (configure is not null)
        {
            builder.ConfigureServices(configure);
        }
    }
}

internal static class Published
{
    /// <summary>The folder of a sample app. The package for tests writes them to a file.</summary>
    public static string PathOf<T>() => JsonSerializer.Deserialize<Dictionary<string, string>>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MvcTestingAppManifest.json")))![typeof(T).Assembly.FullName!];

    /// <summary>Copies the pages of the sample app with React. They are the same in Preact, which only has other packages.</summary>
    /// <param name="library">React or Preact.</param>
    /// <param name="folder">Where to put them.</param>
    public static void Copy(string library, string folder)
    {
        var sample = PathOf<Program>();
        foreach (var file in Directory.GetFiles(sample, "*.json").Concat(Directory.GetFiles(Path.Combine(sample, "Pages"), "*", SearchOption.AllDirectories))
            // The build has put them there.
            .Concat(Directory.GetFiles(Path.Combine(sample, "node_modules/@pageside/headless"))))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(sample, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        if (library == "Preact")
        {
            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, library)))
            {
                File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), overwrite: true);
            }
        }
    }

    /// <summary>Builds the pages, and returns a folder with nothing but the build.</summary>
    /// <param name="library">React or Preact.</param>
    public static async Task<string> BuildAsync(string library)
    {
        var app = Directory.CreateTempSubdirectory("pageside").FullName;
        try
        {
            Copy(library, app);
            var folder = Directory.CreateTempSubdirectory("pageside").FullName;
            using var builder = new ClientBuilder(app, isDevelopment: false);
            (await builder.BuildAsync()).Save(Path.Combine(folder, ClientBuild.Folder));
            return folder;
        }
        finally
        {
            Directory.Delete(app, recursive: true);
        }
    }
}
