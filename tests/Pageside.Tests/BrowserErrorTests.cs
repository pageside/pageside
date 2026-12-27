using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;

namespace Pageside.Tests;

/// <summary>Tests what the log gets of what is sent to it, by browsers and by others.</summary>
public sealed class BrowserErrorTests : IAsyncLifetime
{
    private readonly Lines _log = new();
    private readonly WebApplication _app;

    public BrowserErrorTests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders().AddProvider(_log);
        builder.Services.AddPageside();
        _app = builder.Build();
        _app.MapBrowserErrors();
    }

    [Fact]
    public async Task An_error_is_in_the_log_with_where_it_was()
    {
        var response = await Send("""{ "message": "Error: x", "stack": "at a (b.js:1:2)\n    at c (d.js:3:4)", "path": "/orders" }""");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal((LogLevel.Error, "Error: x\n   at a (b.js:1:2)\n   at c (d.js:3:4)\n   on /orders in Test/1.0"), Assert.Single(_log.Written));
    }

    [Fact]
    public async Task Nobody_can_write_something_that_seems_to_be_from_the_app()
    {
        await Send("""{ "message": "x\r\nfail: Fake\u001b[2J", "path": "/a\nfail: b" }""");

        Assert.Equal((LogLevel.Error, "x\n   fail: Fake [2J\n   on /a\n   fail: b in Test/1.0"), Assert.Single(_log.Written));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "")]
    [InlineData(HttpStatusCode.BadRequest, "[]")]
    [InlineData(HttpStatusCode.BadRequest, "null")]
    [InlineData(HttpStatusCode.BadRequest, """{ "stack": "x" }""")]
    [InlineData(HttpStatusCode.BadRequest, """{ "message": "x""")]
    [InlineData(HttpStatusCode.UnsupportedMediaType, """{ "message": "x" }""", "text/plain")]
    [InlineData(HttpStatusCode.Forbidden, """{ "message": "x" }""", "application/json", "cross-site")]
    public async Task Something_else_is_refused(HttpStatusCode expected, string body, string type = "application/json", string from = "same-origin")
    {
        Assert.Equal(expected, (await Send(body, type, from)).StatusCode);
        Assert.Empty(_log.Written);
    }

    [Fact]
    public async Task One_that_is_too_long_is_refused()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Send($$"""{ "message": "{{new string('x', 40_000)}}" }""")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send($$"""{ "message": "{{new string('x', 50_000)}}" }""")).StatusCode);
    }

    [Fact]
    public async Task The_log_can_not_be_filled()
    {
        // They could be in two different minutes.
        var answers = await Task.WhenAll(Enumerable.Range(0, 300).Select(i => Send($$"""{ "message": "{{i}}" }""")));

        Assert.InRange(answers.Count(a => a.StatusCode == HttpStatusCode.NoContent), 100, 200);
        Assert.All(answers.Where(a => a.StatusCode != HttpStatusCode.NoContent), a => Assert.Equal(HttpStatusCode.TooManyRequests, a.StatusCode));
        Assert.InRange(_log.Written.Count(l => l.Level == LogLevel.Error), 100, 200);
        Assert.InRange(_log.Written.Count(l => l.Level == LogLevel.Warning), 1, 2);
    }

    private Task<HttpResponseMessage> Send(string body, string type = "application/json", string from = "same-origin")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/pageside/errors") { Content = new StringContent(body, Encoding.UTF8, type) };
        request.Headers.Add("Sec-Fetch-Site", from);
        request.Headers.Add("User-Agent", "Test/1.0");
        return _app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);
    }

    public async ValueTask InitializeAsync() => await _app.StartAsync(TestContext.Current.CancellationToken);

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    /// <summary>What the class for errors from browsers writes in the log.</summary>
    private sealed class Lines : ILoggerProvider, ILogger
    {
        private bool _isFromBrowsers;

        public ConcurrentQueue<(LogLevel Level, string Text)> Written { get; private init; } = [];

        public ILogger CreateLogger(string categoryName) => new Lines { Written = Written, _isFromBrowsers = categoryName == "Pageside.BrowserErrors" };

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (_isFromBrowsers)
            {
                Written.Enqueue((logLevel, formatter(state, exception)));
            }
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public void Dispose()
        {
        }
    }
}
