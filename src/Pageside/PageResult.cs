using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Pageside;

/// <summary>
/// Renders a view model with the page that its <see cref="PageAttribute"/> names.
/// </summary>
public sealed class PageResult : IResult, IStatusCodeHttpResult, IValueHttpResult
{
    private readonly PageAttribute _page;

    internal PageResult(object model, int? statusCode = null)
    {
        _page = model.GetType().GetCustomAttribute<PageAttribute>()
            ?? throw new InvalidOperationException(
                $"'{model.GetType()}' can't be shown as a page. Add [Page(\"...\")] with the name of its file.");
        Value = model;
        StatusCode = statusCode;
    }

    /// <summary>The view model.</summary>
    public object Value { get; }

    /// <inheritdoc />
    public int? StatusCode { get; }

    /// <inheritdoc />
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        var services = httpContext.RequestServices;
        var nonce = httpContext.FindCspNonce();
        var language = httpContext.Features.Get<IRequestCultureFeature>()?.RequestCulture.UICulture.Name is { Length: > 0 } culture
            ? culture : services.GetRequiredService<IOptions<PagesideOptions>>().Value.Language;
        var pages = services.GetRequiredService<DotNetPages>();
        RenderedPage rendered;
        if (pages.Find(Value.GetType()) is { } page)
        {
            rendered = pages.Render(page, _page.Name, Value, language);
        }
        else
        {
            var renderer = services.GetService<IJavaScriptRenderer>() ?? throw new InvalidOperationException(
                $"Nothing can show the page '{_page.Name}'. A page in C# needs the package Pageside.CSharp. A page in React needs the "
                + "package Pageside.JavaScript, and AddPagesideJavaScript() in Program.cs.");
            var props = JsonSerializer.Serialize(Value, Value.GetType(), services.GetRequiredService<PageJson>().Options);
            try
            {
                rendered = await renderer.RenderAsync(_page.Name, props, language, httpContext.RequestAborted);
            }
            catch (PageRenderException e) when (e.ReloadTags is not null)
            {
                services.GetRequiredService<ILogger<PageResult>>().LogError("{Message}", e.Message);
                httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
                httpContext.Response.ContentType = "text/html; charset=utf-8";
                await httpContext.Response.WriteAsync(
                    $"<!doctype html><head><meta charset=\"utf-8\"><title>{HtmlEncoder.Default.Encode(_page.Name)}</title>{WithNonce(e.ReloadTags, nonce)}</head><pre>{HtmlEncoder.Default.Encode(e.Message)}</pre>",
                    httpContext.RequestAborted);
                return;
            }
        }

        // The page is a whole document. Pageside adds what the browser needs.
        var (html, head, model) = rendered;
        var headStart = html.IndexOf("<head>", StringComparison.Ordinal) + "<head>".Length;
        var bodyEnd = html.LastIndexOf("</body>", StringComparison.Ordinal);

        if (services.GetRequiredService<BrowserErrors>().IsMapped && head.Contains("<script ", StringComparison.Ordinal))
        {
            // It is first, so that it knows about errors in the others. A page without JavaScript has no errors.
            head = $"<script type=\"module\" src=\"{PagesideExtensions.RequestPath}/{BrowserErrors.Script.File}\"></script>{head}";
        }

        if (StatusCode is { } statusCode)
        {
            httpContext.Response.StatusCode = statusCode;
        }

        httpContext.Response.ContentType = "text/html; charset=utf-8";
        await httpContext.Response.WriteAsync(string.Concat(
            [
                "<!doctype html>",
                html[..headStart],
                "<meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">",
                WithNonce(head, nonce),
                html[headStart..bodyEnd],
                .. model is null ? [] : (string[])["<script id=\"pageside-props\" type=\"application/json\">", model, "</script>"],
                html[bodyEnd..],
            ]),
            httpContext.RequestAborted);
    }

    /// <summary>Marks the tags as Pageside's own, so that the browser runs them when the app has a Content-Security-Policy.</summary>
    /// <param name="tags">Only what Pageside has made. What the page has written itself must not get the nonce.</param>
    /// <param name="nonce">The nonce, if the app has asked for one.</param>
    private static string WithNonce(string tags, string? nonce) => nonce is null ? tags
        : tags.Replace("<script", $"<script nonce=\"{nonce}\"").Replace("<link", $"<link nonce=\"{nonce}\"");
}

/// <summary>
/// The app's own JSON settings from <c>ConfigureHttpJsonOptions</c>, made safe to place inside HTML.
/// ASP.NET Core's default encoder leaves <c>&lt;</c> as it is, so a value could otherwise close the script tag.
/// </summary>
internal sealed class PageJson(IOptions<JsonOptions> options)
{
    public JsonSerializerOptions Options { get; } = new(options.Value.SerializerOptions)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };
}
