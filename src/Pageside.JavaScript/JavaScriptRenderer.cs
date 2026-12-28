using Microsoft.AspNetCore.Hosting;

namespace Pageside;

/// <summary>Renders a page from the latest build.</summary>
internal sealed class JavaScriptRenderer(ClientBuilds builds, PageRenderer renderer, IWebHostEnvironment environment) : IJavaScriptRenderer
{
    /// <inheritdoc />
    public async Task<RenderedPage> RenderAsync(
        string page, string propsJson, string language, CancellationToken cancellationToken)
    {
        var version = await builds.GetAsync(cancellationToken);
        var isDevelopment = version.Id != "";
        if (version.Build is not { } build)
        {
            throw isDevelopment ? new PageRenderException(page, version.Error!) { ReloadTags = version.TagsFor(null) } : new InvalidOperationException(version.Error);
        }

        var files = build.Pages.GetValueOrDefault(page)
            ?? throw new PageRenderException(page, $"Pages/{page}.tsx is missing or has no default export.") { ReloadTags = isDevelopment ? version.TagsFor(null) : null };
        try
        {
            var (html, islands) = await renderer.RenderAsync(build.Server, page, propsJson, language, cancellationToken);
            return new(html, files.HeadTags(islands.Select(i => build.Islands[i])) + version.TagsFor(page), files.Script is null ? null : propsJson);
        }
        catch (PageRenderException e) when (isDevelopment)
        {
            // The browser shows the error, and is loaded again when something is saved.
            var details = build.Server.Aggregate(e.Details, (text, script) => SourceMap.Translate(text, script.Name, script.Map!, environment.ContentRootPath));
            throw new PageRenderException(page, details, e.InnerException) { ReloadTags = version.TagsFor(null) };
        }
    }
}
