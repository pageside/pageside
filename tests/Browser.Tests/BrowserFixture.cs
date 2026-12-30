extern alias cases;
extern alias csjsx;

using System.Collections.Concurrent;
using System.Net;
using csjsx::Orders;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(Browser.Tests.BrowserFixture))]

namespace Browser.Tests;

/// <summary>Runs the sample apps on real ports, and a browser to visit them with. All tests share them.</summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    /// <summary>How many milliseconds to wait for something in a page. The computers that GitHub has can be slow.</summary>
    public const float Timeout = 15_000;

    private Published<Program>? _react;
    private Published<Program>? _preact;
    private readonly WebApplicationFactory<csjsx::Program> _csjsx = new OwnOrders();
    private readonly WebApplicationFactory<cases::Program> _cases = new();
    private IPlaywright? _playwright;

    public IBrowser Browser { get; private set; } = null!;

    /// <summary>The folder with the published pages in React.</summary>
    public string React { get; private set; } = null!;

    /// <summary>The same pages, published with Preact in place of React.</summary>
    public string Preact { get; private set; } = null!;

    /// <summary>The address of each sample app, by the name of what its pages are written in.</summary>
    public Dictionary<string, string> Apps { get; } = [];

    /// <summary>What the app Cases has as long as it runs.</summary>
    public cases::CsjsxApp.Stock Stock => _cases.Services.GetRequiredService<cases::CsjsxApp.Stock>();

    public async ValueTask InitializeAsync()
    {
        StrictPolicy.Use();
        // BROWSER can be firefox or webkit too. Set CHROMIUM_PATH to use a Chromium that is already installed.
        var name = Environment.GetEnvironmentVariable("BROWSER") ?? BrowserType.Chromium;
        var path = name == BrowserType.Chromium ? Environment.GetEnvironmentVariable("CHROMIUM_PATH") : null;
        // It takes a while to download, and the pages can be built at the same time. The tests never show Chromium in a window.
        var browser = path is not null ? Task.FromResult(0) : Task.Run(() =>
            Microsoft.Playwright.Program.Main(name == BrowserType.Chromium ? ["install", "--only-shell", name] : ["install", name]));
        var preact = Published.BuildAsync("Preact");
        React = await Published.BuildAsync("React");
        Preact = await preact;
        Apps["React"] = Start(_react = new(React));
        Apps["Preact"] = Start(_preact = new(Preact));
        Apps["Csjsx"] = Start(_csjsx);
        Apps["Cases"] = Start(_cases);

        if (await browser != 0)
        {
            throw new InvalidOperationException($"Playwright could not install {name}.");
        }

        _playwright = await Playwright.CreateAsync();
        Assertions.SetDefaultExpectTimeout(Timeout);
        Browser = await _playwright[name].LaunchAsync(new() { ExecutablePath = path });
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.DisposeAsync();
        }

        _playwright?.Dispose();
        foreach (var app in (IAsyncDisposable?[])[_react, _preact, _csjsx, _cases])
        {
            if (app is not null)
            {
                await app.DisposeAsync();
            }
        }

        foreach (var folder in new[] { React, Preact }.Where(Directory.Exists))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Gives each visit its own orders, since the page saves what is changed.</summary>
    private sealed class OwnOrders : WebApplicationFactory<csjsx::Program>
    {
        private readonly ConcurrentDictionary<string, OrderStore> _stores = [];

        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.ConfigureServices(services =>
        {
            services.AddHttpContextAccessor();
            services.AddScoped(s => _stores.GetOrAdd(
                s.GetRequiredService<IHttpContextAccessor>().HttpContext!.Request.Headers[Visit.Header].ToString(), _ => new()));
        });
    }

    public static string Start<T>(WebApplicationFactory<T> app) where T : class
    {
        // UseKestrel(0) sets the port after the app is built, and then the app may have started already.
        app.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        app.StartServer();
        return app.ClientOptions.BaseAddress.ToString();
    }
}
