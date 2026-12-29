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
                return Render(engine, page, propsJson, language, out reusable);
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

    private (string Html, IReadOnlyList<string> Islands) Render(JsEngine engine, string page, string propsJson, string language, out bool reusable)
    {
        using var timeout = new CancellationTokenSource(_timeout);
        var interrupt = timeout.Token.Register(engine.Interrupt);
        try
        {
            var result = ((JsArray)engine.Invoke("__pagesideRender", page, propsJson, language)!).Values.ToArray().Select(Runtime.ToStr).ToList();
            return (result[0], result[1..]);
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
        engine.SetFunction("__pagesideLog", 2, a =>
        {
            _logger.Log(
                Runtime.ToStr(a[0]) switch { "error" => LogLevel.Error, "warn" => LogLevel.Warning, _ => LogLevel.Information },
                "{Message}",
                Runtime.ToStr(a[1]));
            return null;
        });
        foreach (var script in scripts)
        {
            engine.Execute(script.Code);
        }

        return engine;
    }

    public void Dispose() => _slots.Dispose();
}
