using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pageside.Build;

namespace Browser.Tests;

/// <summary>A sample app with React or SolidJS, with its pages as they are when it is published.</summary>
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

    /// <summary>Builds the pages, and returns a folder with nothing but the build.</summary>
    public static async Task<string> BuildAsync<T>()
    {
        var folder = Directory.CreateTempSubdirectory("pageside").FullName;
        using var builder = new ClientBuilder(PathOf<T>(), isDevelopment: false);
        (await builder.BuildAsync()).Save(Path.Combine(folder, ClientBuild.Folder));
        return folder;
    }
}
