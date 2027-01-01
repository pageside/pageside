using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orders;

namespace Pageside.Tests;

/// <summary>Tests whole requests against the sample app, which builds its pages when it starts.</summary>
public sealed partial class PageTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>, IAsyncDisposable
{
    private WebApplication? _app;

    private static readonly OrderRow Order = new(1, "Test", 10, OrderStatus.New, new(2026, 12, 1), null);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sends_a_document_rendered_by_React()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/orders", Cancellation);
        var html = await response.Content.ReadAsStringAsync(Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.StartsWith("<!doctype html><html lang=\"sv\"><head><meta charset=\"utf-8\">", html);
        Assert.Matches("<title>Ordrar</title>.*</head>", html);
        Assert.Contains("<th scope=\"row\">Åkessons Bageri</th><td>1 december 2026</td><td>Skickad</td>", html);
    }

    [Fact]
    public async Task Sends_the_view_model_with_the_apps_own_JSON_settings()
    {
        using var client = factory.CreateClient();

        var props = Props(await client.GetStringAsync("/orders", Cancellation));

        var order = props.GetProperty("orders")[0];
        Assert.Equal("shipped", order.GetProperty("status").GetString());
        Assert.Equal("2026-12-01", order.GetProperty("placed").GetString());
        Assert.Equal(1250.50m, order.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task Serves_every_file_that_the_document_links_to()
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/orders", Cancellation);

        // The script that is only there during development has no hash in its name.
        var urls = AssetUrls().Matches(html).Select(m => m.Groups[1].Value).Where(u => !u.StartsWith("/pageside/changes.js")).ToList();

        Assert.Contains(urls, u => u.EndsWith(".css"));
        Assert.Contains(urls, u => u.EndsWith(".js"));
        foreach (var url in urls)
        {
            var response = await client.GetAsync(url, Cancellation);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.MaxAge > TimeSpan.FromDays(300));
        }
    }

    [Fact]
    public async Task What_Pageside_adds_has_the_nonce_when_the_app_has_asked_for_it()
    {
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddTransient<IStartupFilter, Policy>()));
        using var client = app.CreateClient();

        var nonces = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var response = await client.GetAsync("/orders", Cancellation);
            var nonce = response.Headers.GetValues("Content-Security-Policy").Single();
            var tags = Tags().Matches(await response.Content.ReadAsStringAsync(Cancellation)).Select(m => m.Value).ToList();
            // The one with the view model is only data.
            Assert.All(tags.Where(t => !t.Contains("application/json")), tag => Assert.Contains($" nonce=\"{nonce}\"", tag));
            Assert.True(tags.Count > 3);
            nonces.Add(nonce);
        }

        Assert.Equal(2, nonces.Distinct().Count());
        using var other = factory.CreateClient();
        Assert.DoesNotContain("nonce", await other.GetStringAsync("/orders", Cancellation));
    }

    private sealed class Policy : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, next) =>
            {
                context.Response.Headers.ContentSecurityPolicy = context.GetCspNonce();
                return next(context);
            });
            next(app);
        };
    }

    [GeneratedRegex("<(script|link)[^>]*>")]
    private static partial Regex Tags();

    [Fact]
    public async Task A_value_can_not_break_out_of_the_document()
    {
        const string attack = "</script><script>alert(1)</script>";
        using var client = CreateClient(app => app.MapPage("/test", () => new OrdersIndex([Order with { Customer = attack }])));

        var html = await client.GetStringAsync("/test", Cancellation);

        Assert.DoesNotContain("<script>alert", html);
        Assert.Equal(attack, Props(html).GetProperty("orders")[0].GetProperty("customer").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_script_for_errors_is_before_the_others_when_the_app_wants_it(bool isWanted)
    {
        using var client = CreateClient(app =>
        {
            app.MapPage("/test", () => new OrdersIndex([Order]));
            if (isWanted)
            {
                app.UsePageside();
                app.MapBrowserErrors();
            }
        });

        var html = await client.GetStringAsync("/test", Cancellation);

        var first = AssetUrls().Match(html).Groups[1].Value;
        Assert.Equal(isWanted, first.StartsWith("/pageside/errors-"));
        Assert.Equal(isWanted, html.Contains("/pageside/errors-"));
        if (isWanted)
        {
            Assert.Contains("unhandledrejection", await client.GetStringAsync(first, Cancellation));
        }
    }

    [Theory]
    [InlineData("en", null, true)]
    [InlineData("sv", "sv-SE,sv;q=0.9", false)]
    [InlineData("en-GB", "en-GB", false)]
    public async Task The_document_has_the_language_of_the_request(string expected, string? accepted, bool isTheApps)
    {
        using var client = CreateClient(app =>
        {
            if (!isTheApps)
            {
                app.UseRequestLocalization("sv", "en-GB");
            }

            app.MapPage("/test", () => new OrdersIndex([Order]));
        });
        client.DefaultRequestHeaders.Add("Accept-Language", accepted ?? "sv");

        Assert.StartsWith($"<!doctype html><html lang=\"{expected}\">", await client.GetStringAsync("/test", Cancellation));
    }

    [Fact]
    public async Task A_page_endpoint_can_return_another_result()
    {
        using var client = CreateClient(app => app.MapPage("/test", () => Results.NotFound()));

        var response = await client.GetAsync("/test", Cancellation);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_page_can_have_another_status_code()
    {
        using var client = CreateClient(app => app.MapPage(
            "/test", () => Results.Extensions.Page(new OrdersIndex([Order]), StatusCodes.Status410Gone)));

        var response = await client.GetAsync("/test", Cancellation);

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Contains("<h1>Ordrar</h1>", await response.Content.ReadAsStringAsync(Cancellation));
    }

    [Fact]
    public async Task A_view_model_without_a_page_gives_an_error_that_says_what_to_do()
    {
        using var client = CreateClient(app => app.MapPage("/test", () => Order), Environments.Production);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/test", Cancellation));

        Assert.Contains("Add [Page(", error.Message);
    }

    [Page("Orders/Missing")]
    private sealed record MissingPage;

    [Fact]
    public async Task A_page_without_a_TSX_file_gives_an_error_that_names_the_file()
    {
        using var client = CreateClient(app => app.MapPage("/test", () => new MissingPage()));

        var response = await client.GetAsync("/test", Cancellation);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains("Pages/Orders/Missing.tsx is missing", await response.Content.ReadAsStringAsync(Cancellation));
    }

    [Fact]
    public async Task A_React_page_without_AddPagesideJavaScript_gives_an_error_that_says_what_to_add()
    {
        using var client = CreateClient(app => app.MapPage("/test", () => new OrdersIndex([Order])), Environments.Production, addJavaScript: false);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/test", Cancellation));

        Assert.Contains("AddPagesideJavaScript()", error.Message);
    }

    /// <summary>A client for an app of its own that has the sample's pages.</summary>
    private HttpClient CreateClient(Action<WebApplication> map, string? environment = null, bool addJavaScript = true)
    {
        var sample = factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = sample,
            // Only its own view models are in models.ts.
            ApplicationName = typeof(OrderRow).Assembly.GetName().Name,
            EnvironmentName = environment ?? Environments.Development,
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddPageside();
        if (addJavaScript)
        {
            builder.Services.AddPagesideJavaScript();
        }

        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        _app = builder.Build();
        map(_app);
        _app.Start();
        return _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    private static JsonElement Props(string html) =>
        JsonDocument.Parse(PropsScript().Match(html).Groups[1].Value).RootElement;

    [GeneratedRegex("""<script id="pageside-props"[^>]*>(.*?)</script>""")]
    private static partial Regex PropsScript();

    [GeneratedRegex("""(?:href|src)="(/pageside/[^"]+)""")]
    private static partial Regex AssetUrls();
}
