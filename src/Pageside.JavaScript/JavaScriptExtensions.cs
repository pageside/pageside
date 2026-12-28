using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Pageside;

/// <summary>Adds pages in React and SolidJS to an app that uses Pageside.</summary>
public static class JavaScriptExtensions
{
    /// <summary>
    /// Renders pages in React and SolidJS on the server. Pages in C# don't need it. During development it also writes
    /// the types of the view models to <c>Pages/models.ts</c>, and builds the pages when the app starts and each time one is saved.
    /// </summary>
    public static IServiceCollection AddPagesideJavaScript(this IServiceCollection services, Action<JavaScriptOptions>? configure = null)
    {
        var options = services.AddOptions<JavaScriptOptions>()
            .Validate(o => o.MaxRenderers > 0, "JavaScriptOptions.MaxRenderers must be at least 1.")
            .Validate(o => o.RenderTimeout > TimeSpan.Zero, "JavaScriptOptions.RenderTimeout must be positive.")
            .ValidateOnStart();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        // The types come first, so that the pages are built once when the app starts.
        services.AddHostedService<ModelTypes>();
        services.AddSingleton<ClientBuilds>();
        services.AddSingleton<IStartupFilter>(s => s.GetRequiredService<ClientBuilds>());
        services.AddHostedService(s => s.GetRequiredService<ClientBuilds>());
        services.AddSingleton<V8PageRenderer>();
        return services.AddSingleton<IJavaScriptRenderer, JavaScriptRenderer>();
    }
}
