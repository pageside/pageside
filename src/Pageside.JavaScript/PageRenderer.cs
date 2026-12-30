using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pageside.Build;
using Pageside.Engine;

namespace Pageside;

/// <summary>
/// Renders pages in a pool of JavaScript engines. An engine renders one page at a time.
/// </summary>
internal sealed class PageRenderer : IDisposable
{
    private readonly ConcurrentBag<(JsEngine Engine, IReadOnlyList<ServerScript> Scripts)> _idle = [];
    private readonly SemaphoreSlim _slots;
    private readonly TimeSpan _timeout;
    private readonly ILogger _logger;

    public PageRenderer(IOptions<JavaScriptOptions> options, ILogger<PageRenderer> logger)
    {
        _slots = new(options.Value.MaxRenderers);
        _timeout = options.Value.RenderTimeout;
        _logger = logger;
    }

    /// <summary>Returns the whole document as HTML, and the names of the files with islands in it.</summary>
    /// <param name="scripts">The build for the server. It only changes during development.</param>
    /// <param name="page">Name of the page.</param>
    /// <param name="propsJson">The view model.</param>
    /// <param name="language">The <c>lang</c> attribute of the document.</param>
    /// <param name="cancellationToken">Ends the wait for a renderer.</param>
    public async Task<(string Html, IReadOnlyList<string> Islands)> RenderAsync(
        IReadOnlyList<ServerScript> scripts, string page, string propsJson, string language, CancellationToken cancellationToken)
    {
        var result = await InvokeAsync(scripts, page, "__pagesideRender", [page, propsJson, language], cancellationToken);
        return (result[0], result[1..]);
    }

    /// <summary>
    /// Does what the first visitors would have to wait for otherwise. The pages are loaded one at a time, so that somebody who comes in the
    /// meantime doesn't wait for all of them.
    /// </summary>
    /// <param name="scripts">The build for the server.</param>
    /// <param name="pages">Names of the pages.</param>
    /// <param name="cancellationToken">Stops before the next page.</param>
    public async Task WarmUpAsync(IReadOnlyList<ServerScript> scripts, IEnumerable<string> pages, CancellationToken cancellationToken)
    {
        // Everybody needs an engine.
        await TryAsync("", "__pagesideStart");
        // Many apps are started by their first visitor. The other pages must not take the processor from that one.
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        foreach (var page in pages)
        {
            await TryAsync(page, "__pagesideLoad", page);
        }

        async Task TryAsync(string page, string function, params object?[] arguments)
        {
            try
            {
                await InvokeAsync(scripts, page, function, arguments, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Whoever opens the page gets to know what is wrong.
            }
        }
    }

    /// <summary>Calls a function in an engine that is free, and returns the texts that it gives.</summary>
    private async Task<List<string>> InvokeAsync(
        IReadOnlyList<ServerScript> scripts, string page, string function, object?[] arguments, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            JsEngine? engine = null;
            while (engine is null && _idle.TryTake(out var idle))
            {
                // One from an older build isn't used again.
                engine = ReferenceEquals(idle.Scripts, scripts) ? idle.Engine : null;
            }

            engine ??= CreateEngine(scripts);

            var reusable = false;
            try
            {
                return Invoke(engine, page, function, arguments, out reusable);
            }
            finally
            {
                if (reusable)
                {
                    _idle.Add((engine, scripts));
                }
            }
        }
        finally
        {
            _slots.Release();
        }
    }

    private List<string> Invoke(JsEngine engine, string page, string function, object?[] arguments, out bool reusable)
    {
        using var timeout = new CancellationTokenSource(_timeout);
        var interrupt = timeout.Token.Register(engine.Interrupt);
        try
        {
            return engine.Invoke(function, arguments) is JsArray texts ? [.. texts.Values.ToArray().Select(Runtime.ToStr)] : [];
        }
        catch (TimeoutException e)
        {
            throw new PageRenderException(page, $"It took longer than {_timeout.TotalSeconds:0.###} seconds.", e);
        }
        catch (JsException e)
        {
            throw new PageRenderException(page, e.Details, e);
        }
        catch (InsufficientExecutionStackException)
        {
            // It has thousands of lines about where it was, and all of them would be in the log.
            throw new PageRenderException(page, "RangeError: Maximum call stack size exceeded");
        }
        finally
        {
            // Waits for a running callback, so that a late interrupt can't hit the next page.
            interrupt.Dispose();
            reusable = !timeout.IsCancellationRequested;
        }
    }

    private JsEngine CreateEngine(IReadOnlyList<ServerScript> scripts)
    {
        var engine = new JsEngine();
        WebFunctions.AddTo(engine, (level, message) => _logger.Log(
            level switch { "error" => LogLevel.Error, "warn" => LogLevel.Warning, _ => LogLevel.Information }, "{Message}", message));
        foreach (var script in scripts)
        {
            engine.Execute(script.Code);
        }

        return engine;
    }

    public void Dispose() => _slots.Dispose();
}
