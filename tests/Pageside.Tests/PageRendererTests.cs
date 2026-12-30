using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Tests the pool of engines with small scripts in place of a built React app.</summary>
public sealed class PageRendererTests
{
    private ServerScript[] _scripts = [];

    [Theory]
    [InlineData("while (true);")]
    [InlineData("(' '.repeat(1e6) + 'x').replace(/\\s+$/, '')")]
    [InlineData("(function f(n) { return n < 2 ? n : f(n - 1) + f(n - 2) })(90)")]
    public async Task Stops_a_page_that_never_finishes_and_renders_the_next_one(string stuck)
    {
        using var renderer = Create(
            $"globalThis.__pagesideRender = page => {{ if (page === 'Stuck') {stuck}; return [page] }}",
            new() { MaxRenderers = 1, RenderTimeout = TimeSpan.FromMilliseconds(200) });

        var error = await Assert.ThrowsAsync<PageRenderException>(() => Render(renderer, "Stuck"));

        Assert.Equal("Stuck", error.Page);
        Assert.Contains("longer than 0.2 seconds", error.Message);
        Assert.Equal("Fine", await Render(renderer, "Fine"));
    }

    [Fact]
    public async Task Reports_the_page_and_the_JavaScript_error_and_keeps_the_renderer()
    {
        using var renderer = Create(
            """
            let count = 0
            globalThis.__pagesideRender = page => {
              count++
              if (page === 'Broken') throw new Error('no customer')
              return [String(count)]
            }
            """,
            new() { MaxRenderers = 1 });

        var error = await Assert.ThrowsAsync<PageRenderException>(() => Render(renderer, "Broken"));

        Assert.Contains("'Broken'", error.Message);
        Assert.Contains("no customer", error.Message);
        Assert.Contains("server.js", error.Message);
        Assert.Equal("2", await Render(renderer, "Fine"));
    }

    [Fact]
    public async Task A_page_that_goes_too_deep_does_not_end_the_app()
    {
        using var renderer = Create(
            """
            const down = () => down() + 1
            globalThis.__pagesideRender = page => {
              if (page === 'Json') JSON.parse('['.repeat(1e6))
              if (page === 'Calls') down()
              return [page]
            }
            """,
            new() { MaxRenderers = 1 });

        foreach (var page in new[] { "Json", "Calls" })
        {
            var error = await Assert.ThrowsAsync<PageRenderException>(() => Render(renderer, page));

            Assert.Equal($"The page '{page}' could not be rendered. RangeError: Maximum call stack size exceeded", error.Message);
            Assert.InRange(error.ToString().Length, 0, 10_000);
        }

        Assert.Equal("Fine", await Render(renderer, "Fine"));
    }

    [Fact]
    public async Task Renders_at_most_MaxRenderers_pages_at_a_time()
    {
        // Each engine counts its own pages, so a "1" is the first page of a new one.
        var pages = new WaitsForAnother();
        using var renderer = Create(
            """
            let count = 0
            globalThis.__pagesideRender = () => {
              __pagesideLog('info', 'Rendering')
              return [String(++count)]
            }
            """,
            new() { MaxRenderers = 2, RenderTimeout = TimeSpan.FromMinutes(1) },
            pages);

        var counts = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(() => Render(renderer, "Any"))));

        Assert.Equal(2, pages.Most);
        Assert.Equal(2, counts.Count(c => c == "1"));
    }

    [Fact]
    public async Task A_cancelled_request_leaves_the_queue()
    {
        var held = new WaitsForTheTest();
        using var renderer = Create(
            "globalThis.__pagesideRender = page => { if (page === 'Slow') __pagesideLog('info', 'Rendering'); return [page] }",
            new() { MaxRenderers = 1, RenderTimeout = TimeSpan.FromMinutes(1) },
            held);
        var slow = Task.Run(() => Render(renderer, "Slow"), TestContext.Current.CancellationToken);
        await held.IsThere.WaitAsync(TestContext.Current.CancellationToken);

        using var request = new CancellationTokenSource(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => renderer.RenderAsync(_scripts, "Next", "{}", "en", request.Token));
        Assert.False(slow.IsCompleted);
        held.LetGo();
        Assert.Equal("Slow", await slow);
    }

    [Fact]
    public async Task Loads_one_page_at_a_time_and_goes_on_after_one_that_is_broken()
    {
        using var renderer = Create(
            """
            const loaded = []
            globalThis.__pagesideStart = () => loaded.push('Engine')
            globalThis.__pagesideLoad = page => {
              if (page === 'Broken') throw new Error('no customer')
              loaded.push(page)
            }
            globalThis.__pagesideRender = () => [loaded.join()]
            """,
            new() { MaxRenderers = 1 });
        Task<string>? inTheMeantime = null;

        await renderer.WarmUpAsync(_scripts, Pages(), TestContext.Current.CancellationToken);

        Assert.Equal("Engine,First", await inTheMeantime!);
        Assert.Equal("Engine,First,Last", await Render(renderer, "Any"));

        IEnumerable<string> Pages()
        {
            yield return "First";
            inTheMeantime = Render(renderer, "Any");
            yield return "Broken";
            yield return "Last";
        }
    }

    private PageRenderer Create(string script, JavaScriptOptions options, ILogger<PageRenderer>? logger = null)
    {
        _scripts = [new("server.js", script)];
        return new(Options.Create(options), logger ?? NullLogger<PageRenderer>.Instance);
    }

    private async Task<string> Render(PageRenderer renderer, string page) =>
        (await renderer.RenderAsync(_scripts, page, "{}", "en", TestContext.Current.CancellationToken)).Html;

    /// <summary>A page that writes to this log waits there until the test lets it go.</summary>
    private sealed class WaitsForTheTest : ILogger<PageRenderer>
    {
        private readonly TaskCompletionSource _isThere = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _mayGo = new();

        /// <summary>Is done when a page waits.</summary>
        public Task IsThere => _isThere.Task;

        public void LetGo() => _mayGo.Set();

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _isThere.TrySetResult();
            _mayGo.Wait(TimeSpan.FromSeconds(30));
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    }

    /// <summary>
    /// A page that writes to this log waits there until another one has done so too. So two are rendered at the same time, also on a slow
    /// computer. Then it stays a little longer, so that a third has time to come if it is let in.
    /// </summary>
    private sealed class WaitsForAnother : ILogger<PageRenderer>
    {
        private readonly ManualResetEventSlim _two = new();
        private int _now;
        private int _most;

        /// <summary>How many there were at the same time.</summary>
        public int Most => _most;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_two)
            {
                _most = Math.Max(_most, ++_now);
                if (_now == 2)
                {
                    _two.Set();
                }
            }

            _two.Wait(TimeSpan.FromSeconds(30));
            Thread.Sleep(20);
            lock (_two)
            {
                _now--;
            }
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    }
}
