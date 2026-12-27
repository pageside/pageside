using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Pageside;

/// <summary>Adds V8 to an app that uses Pageside.</summary>
public static class V8Extensions
{
    /// <summary>
    /// Renders pages in React and SolidJS on the server. Pages in C# don't need it. During development it also writes
    /// the types of the view models to <c>Pages/models.ts</c>, and builds the pages when the app starts and each time one is saved.
    /// </summary>
    public static IServiceCollection AddPagesideV8(this IServiceCollection services, Action<V8Options>? configure = null)
    {
        var options = services.AddOptions<V8Options>()
            .Validate(o => o.MaxRenderers > 0, "V8Options.MaxRenderers must be at least 1.")
            .Validate(o => o.RenderTimeout > TimeSpan.Zero, "V8Options.RenderTimeout must be positive.")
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
