extern alias glimt;
extern alias solid;

using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Norrsken;

namespace Browser.Tests;

/// <summary>
/// Tests what happens while a new version of an app replaces another. The sample apps have the same page but no file in common,
/// so here they are versions of one app.
/// </summary>
public sealed class VersionTests(BrowserFixture fixture) : IAsyncDisposable
{
    private readonly string _shared = Directory.CreateTempSubdirectory("norrsken").FullName;
    private readonly List<IAsyncDisposable> _apps = [];

    [Fact]
    public async Task A_page_gets_its_files_from_a_server_with_another_version()
    {
        string[] versions = [Start<Program>(), Start<solid::Program>(), Start<glimt::Program>()];

        // The first gets them from one that started later, and the others from one that started before.
        for (var i = 0; i < versions.Length; i++)
        {
            await Check(versions[i], versions[(i + 1) % versions.Length]);
        }
    }

    [Fact]
    public async Task A_new_server_finds_the_files_that_are_already_there()
    {
        Start<glimt::Program>();
        var before = Files();
        Assert.Contains(before.Keys, name => name.EndsWith(".css"));

        await Check(Start<glimt::Program>(), Start<Program>());

        Assert.All(before, file => Assert.Equal(file.Value, Files()[file.Key]));
        Assert.All(Files().Keys, name => Assert.Matches(@"-[\w-]{8,10}\.(js|css)$", name));

        Dictionary<string, DateTime> Files() =>
            Directory.EnumerateFiles(_shared, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.GetLastWriteTimeUtc);
    }

    /// <summary>Visits a page on one server, when another has to answer everything after the page itself.</summary>
    private async Task Check(string pages, string files)
    {
        await using var context = await fixture.Browser.NewContextAsync(new() { BaseURL = pages });
        context.SetDefaultTimeout(5000);
        var page = await context.NewPageAsync();
        var answers = new ConcurrentBag<(string Url, int Status, string Cache)>();
        await page.RouteAsync("**/norrsken/**", async route =>
        {
            var answer = await route.FetchAsync(new() { Url = files + new Uri(route.Request.Url).PathAndQuery[1..] });
            answers.Add((route.Request.Url, answer.Status, answer.Headers.GetValueOrDefault("cache-control", "")));
            await route.FulfillAsync(new() { Response = answer });
        });

        await page.GotoAsync("/orders");
        await page.GetByLabel("Sök kund").FillAsync("öster");

        await Assertions.Expect(page.GetByRole(AriaRole.Row)).ToHaveCountAsync(2);
        Assert.Contains(answers, a => a.Url.EndsWith(".css"));
        Assert.All(answers, a => Assert.Equal((200, "public, max-age=31536000, immutable"), (a.Status, a.Cache)));
    }

    private string Start<T>() where T : class
    {
        var app = new Version<T>(_shared);
        _apps.Add(app);
        return BrowserFixture.Start(app);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var app in _apps)
        {
            await app.DisposeAsync();
        }

        Directory.Delete(_shared, recursive: true);
    }

    private sealed class Version<T>(string shared) : WebApplicationFactory<T> where T : class
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.ConfigureServices(services =>
            services.Configure<NorrskenOptions>(options => options.SharedPath = shared));
    }
}
