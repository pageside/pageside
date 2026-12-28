using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Pageside;

[assembly: HostingStartup(typeof(Browser.Tests.StrictPolicy))]

namespace Browser.Tests;

/// <summary>
/// Gives all apps in the tests a Content-Security-Policy where nothing runs without the nonce. The browser writes an error for each
/// thing that it stops, and then the test fails.
/// </summary>
internal sealed class StrictPolicy : IHostingStartup, IStartupFilter
{
    /// <summary>Has to be called before the apps start.</summary>
    public static void Use() => Environment.SetEnvironmentVariable("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", typeof(StrictPolicy).Assembly.GetName().Name);

    public void Configure(IWebHostBuilder builder) => builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(this));

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, next) =>
        {
            var nonce = context.GetCspNonce();
            // What is written in an attribute can't have a nonce. One page has CSS there, and another has JavaScript.
            var attributes = context.Request.Path.Value switch
            {
                "/cases" => "style-src-attr 'unsafe-inline'; ",
                "/islands" => "script-src-attr 'unsafe-inline'; ",
                _ => "",
            };
            context.Response.Headers.ContentSecurityPolicy =
                $"default-src 'self'; script-src 'nonce-{nonce}' 'strict-dynamic'; style-src 'nonce-{nonce}'; {attributes}img-src 'self' data:; object-src 'none'; base-uri 'none'";
            return next(context);
        });
        next(app);
    };
}
