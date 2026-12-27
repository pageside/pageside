using Microsoft.AspNetCore.Hosting;

namespace Pageside;

/// <summary>Renders a page from the latest build.</summary>
internal sealed class JavaScriptRenderer(ClientBuilds builds, V8PageRenderer v8, IWebHostEnvironment environment) : IJavaScriptRenderer
{
    /// <inheritdoc />
    public async Task<(string Html, string HeadTags)> RenderAsync(
        string page, string propsJson, string language, CancellationToken cancellationToken)
    {
        var version = await builds.GetAsync(cancellationToken);
        var isDevelopment = version.Tags != "";
        if (version.Build is not { } build)
        {
            throw isDevelopment ? new PageRenderException(page, version.Error!) { ReloadTags = version.Tags } : new InvalidOperationException(version.Error);
        }

        var files = build.Pages.GetValueOrDefault(page)
            ?? throw new PageRenderException(page, $"Pages/{page}.tsx is missing or has no default export.") { ReloadTags = isDevelopment ? version.Tags : null };
        try
        {
            return (await v8.RenderAsync(build.Server, page, propsJson, language, cancellationToken), files.HeadTags() + version.Tags);
        }
        catch (PageRenderException e) when (isDevelopment)
        {
            // The browser shows the error, and is loaded again when something is saved.
            var details = SourceMap.Translate(e.Details, "server.js", build.ServerMap!, environment.ContentRootPath);
            throw new PageRenderException(page, details, e.InnerException) { ReloadTags = version.Tags };
        }
    }
}
