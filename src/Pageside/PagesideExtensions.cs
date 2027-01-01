using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Pageside;

/// <summary>Adds Pageside to an ASP.NET Core app.</summary>
public static class PagesideExtensions
{
    internal const string RequestPath = "/pageside";

    /// <summary>File names have a hash of the content, so a file never changes.</summary>
    private const string Forever = "public, max-age=31536000, immutable";

    private static readonly object s_nonce = new();

    /// <summary>Adds the services that show pages. Pages in React also need the package Pageside.JavaScript.</summary>
    public static IServiceCollection AddPageside(this IServiceCollection services, Action<PagesideOptions>? configure = null)
    {
        var options = services.AddOptions<PagesideOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.AddSingleton<PageJson>();
        services.AddSingleton<DotNetPages>();
        services.AddSingleton<BrowserErrors>();
        return services;
    }

    /// <summary>Serves the JavaScript and CSS of the pages.</summary>
    public static IApplicationBuilder UsePageside(this IApplicationBuilder app)
    {
        var pages = app.ApplicationServices.GetRequiredService<DotNetPages>();
        var environment = app.ApplicationServices.GetRequiredService<IWebHostEnvironment>();
        // During development they change all the time, and don't have far to go.
        var isCompressed = !environment.IsDevelopment();
        app.Use((context, next) =>
            context.Request.Path.StartsWithSegments(RequestPath, out var rest) && pages.FindFile(rest.Value!.TrimStart('/')) is { } file
                ? WriteAsync(context, file, isCompressed)
                : next(context));

        var options = app.ApplicationServices.GetRequiredService<IOptions<PagesideOptions>>().Value;
        // Pageside.Build puts the pages in React here when the app is published.
        var build = Path.Combine(environment.ContentRootPath, "pageside");
        // Without this folder, no page has anything for browsers.
        var directory = Path.Combine(build, "client");
        var hasFiles = Directory.Exists(directory);
        if (hasFiles)
        {
            ServeFolder(app, directory);
        }

        if (options.SharedPath is { } path)
        {
            // They have to be there before this server sends any page.
            var shared = Path.Combine(environment.ContentRootPath, path);
            SharedFiles.Add(shared, pages.Files, hasFiles ? directory : null);
            ServeFolder(app, shared);
        }

        // During development, the pages are built while the app runs.
        return Directory.Exists(build) || pages.Any || environment.IsDevelopment() ? app : throw new InvalidOperationException(
            $"There is no client build in '{build}'. It is made by 'dotnet publish'. While you develop, the environment has to be Development.");
    }

    private static void ServeFolder(IApplicationBuilder app, string directory)
    {
        var files = new PhysicalFileProvider(directory);
        foreach (var compression in Compression.All)
        {
            app.UseWhen(
                context => context.Request.Path.StartsWithSegments(RequestPath) && Accepts(context.Request, compression),
                branch => Serve(branch, new CompressedFiles(files, compression), compression));
        }

        // Those who can't have them smaller, and files that don't get smaller, such as images.
        Serve(app, files, compression: null);
    }

    private static void Serve(IApplicationBuilder app, IFileProvider files, Compression? compression) => app.UseStaticFiles(new StaticFileOptions
    {
        RequestPath = RequestPath,
        FileProvider = files,
        OnPrepareResponse = context => SetHeaders(context.Context.Response, compression),
    });

    private static Task WriteAsync(HttpContext context, PageAsset file, bool isCompressed)
    {
        var compression = isCompressed ? Array.Find(Compression.All, c => Accepts(context.Request, c)) : null;
        var content = compression is null ? file.Content : file.Compressed(compression);
        context.Response.ContentType = file.IsStyle ? "text/css; charset=utf-8" : "text/javascript; charset=utf-8";
        context.Response.ContentLength = content.Length;
        SetHeaders(context.Response, compression);
        return HttpMethods.IsHead(context.Request.Method) ? Task.CompletedTask : context.Response.Body.WriteAsync(content).AsTask();
    }

    private static bool Accepts(HttpRequest request, Compression compression) => request.GetTypedHeaders().AcceptEncoding
        .Any(e => e.Quality != 0 && e.Value.Equals(compression.Name, StringComparison.OrdinalIgnoreCase));

    private static void SetHeaders(HttpResponse response, Compression? compression)
    {
        response.Headers.CacheControl = Forever;
        // What is between the server and the browser can also keep files, and must not give one to a browser that can't read it.
        response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptEncoding);
        if (compression is not null)
        {
            response.Headers.ContentEncoding = compression.Name;
        }
    }

    /// <summary>Finds the files that have been made smaller, by the names that they had before.</summary>
    private sealed class CompressedFiles(PhysicalFileProvider files, Compression compression) : IFileProvider
    {
        public IFileInfo GetFileInfo(string subpath) => files.GetFileInfo(subpath + compression.Extension);

        public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;

        public IChangeToken Watch(string filter) => NullChangeToken.Singleton;
    }

    /// <summary>
    /// The nonce for the Content-Security-Policy of this response. It is a new one for each request. Pageside puts it on the scripts and the
    /// CSS that it adds to a page, once the app has asked for it.
    /// </summary>
    public static string GetCspNonce(this HttpContext context)
    {
        if (context.FindCspNonce() is not { } nonce)
        {
            context.Items[s_nonce] = nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        }

        return nonce;
    }

    /// <summary>The nonce, or null when nobody has asked for one.</summary>
    internal static string? FindCspNonce(this HttpContext context) => context.Items.TryGetValue(s_nonce, out var nonce) ? (string?)nonce : null;

    /// <summary>
    /// Maps a GET endpoint whose view model is shown as a page. The view model needs a <see cref="PageAttribute"/>.
    /// The handler can also return an <see cref="IResult"/>, such as <c>Results.NotFound()</c>.
    /// </summary>
    public static RouteHandlerBuilder MapPage(
        this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string pattern, Delegate handler) =>
        endpoints.MapGet(pattern, handler)
            .ExcludeFromDescription()
            .AddEndpointFilter(async (context, next) => await next(context) switch
            {
                IResult result => result,
                null => throw new InvalidOperationException(
                    $"The page '{pattern}' returned null. Return Results.NotFound() when there is nothing to show."),
                var model => new PageResult(model),
            });

    /// <summary>
    /// Maps the methods in classes marked <see cref="ServerAttribute"/> that the pages call. Attributes on a class or a method,
    /// such as <c>[Authorize]</c>, are for its endpoints. What is added to the result is for all of them.
    /// </summary>
    public static IEndpointConventionBuilder MapServerCalls(this IEndpointRouteBuilder endpoints)
    {
        var pages = endpoints.ServiceProvider.GetRequiredService<DotNetPages>();
        var calls = new ServerCallEndpoints(pages);
        endpoints.DataSources.Add(calls);
        pages.HasEndpoints = true;
        if (endpoints.ServiceProvider.GetRequiredService<IWebHostEnvironment>().IsDevelopment())
        {
            endpoints.ServiceProvider.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted
                .Register(() => ServerCallEndpoints.FindOpen(endpoints.ServiceProvider));
        }

        return calls;
    }

    /// <summary>
    /// Writes errors in the JavaScript of the pages in the app's log, from the browsers of those who use the app. The pages get a
    /// small script that sends them.
    /// </summary>
    public static IEndpointConventionBuilder MapBrowserErrors(this IEndpointRouteBuilder endpoints)
    {
        var errors = endpoints.ServiceProvider.GetRequiredService<BrowserErrors>();
        errors.IsMapped = true;
        return endpoints.MapPost($"{RequestPath}/errors", (Delegate)errors.ReceiveAsync).ExcludeFromDescription();
    }

    /// <summary>
    /// Shows a view model as a page. Use it when an endpoint returns different kinds of results,
    /// or a page with another status code than 200.
    /// </summary>
    public static IResult Page(this IResultExtensions results, object model, int? statusCode = null) =>
        new PageResult(model, statusCode);
}
