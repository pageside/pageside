namespace Pageside;

/// <summary>Renders pages in React and SolidJS on the server. The package Pageside.JavaScript has one.</summary>
public interface IJavaScriptRenderer
{
    /// <summary>Renders a page.</summary>
    /// <param name="page">Name of the page, as given to <see cref="PageAttribute"/>.</param>
    /// <param name="propsJson">The view model.</param>
    /// <param name="language">The <c>lang</c> attribute of the document.</param>
    /// <param name="cancellationToken">Ends the wait for a renderer.</param>
    Task<RenderedPage> RenderAsync(string page, string propsJson, string language, CancellationToken cancellationToken);
}

/// <summary>A page that has been rendered on the server.</summary>
/// <param name="Html">The whole document.</param>
/// <param name="HeadTags">The tags that the browser needs in the head of the document.</param>
/// <param name="ModelJson">The view model, when the browser takes over the page and needs it. It must be safe to place inside HTML.</param>
public sealed record RenderedPage(string Html, string HeadTags, string? ModelJson);
