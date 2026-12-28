using System.Collections.Concurrent;
using Microsoft.ClearScript;
using Microsoft.ClearScript.V8;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Pageside;

/// <summary>
/// Renders pages in a pool of V8 instances. An instance renders one page at a time.
/// </summary>
internal sealed class V8PageRenderer : IDisposable
{
    private readonly ConcurrentBag<(V8ScriptEngine Engine, string Script)> _idle = [];
    private readonly SemaphoreSlim _slots;
    private readonly TimeSpan _timeout;
    private readonly ILogger _logger;

    public V8PageRenderer(IOptions<JavaScriptOptions> options, ILogger<V8PageRenderer> logger)
    {
        _slots = new(options.Value.MaxRenderers);
        _timeout = options.Value.RenderTimeout;
        _logger = logger;
    }

    /// <summary>Returns the whole document as HTML, and the names of the files with islands in it.</summary>
    /// <param name="script">The build for the server. It only changes during development.</param>
    /// <param name="page">Name of the page.</param>
    /// <param name="propsJson">The view model.</param>
    /// <param name="language">The <c>lang</c> attribute of the document.</param>
    /// <param name="cancellationToken">Ends the wait for a renderer.</param>
    public async Task<(string Html, IReadOnlyList<string> Islands)> RenderAsync(string script, string page, string propsJson, string language, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            V8ScriptEngine? engine = null;
            while (engine is null && _idle.TryTake(out var idle))
            {
                if (ReferenceEquals(idle.Script, script))
                {
                    engine = idle.Engine;
                }
                else
                {
                    idle.Engine.Dispose();
                }
            }

            engine ??= CreateEngine(script);

            var reusable = false;
            try
            {
                return Render(engine, page, propsJson, language, out reusable);
            }
            finally
            {
                if (reusable)
                {
                    _idle.Add((engine, script));
                }
                else
                {
                    engine.Dispose();
                }
            }
        }
        finally
        {
            _slots.Release();
        }
    }

    private (string Html, IReadOnlyList<string> Islands) Render(V8ScriptEngine engine, string page, string propsJson, string language, out bool reusable)
    {
        using var timeout = new CancellationTokenSource(_timeout);
        var interrupt = timeout.Token.Register(engine.Interrupt);
        try
        {
            var result = ((IList<object>)engine.Invoke("__pagesideRender", page, propsJson, language)).Cast<string>().ToList();
            return (result[0], result[1..]);
        }
        catch (ScriptInterruptedException e)
        {
            throw new PageRenderException(page, $"It took longer than {_timeout.TotalSeconds:0.###} seconds.", e);
        }
        catch (ScriptEngineException e)
        {
            throw new PageRenderException(page, e.ErrorDetails ?? e.Message, e);
        }
        finally
        {
            // Waits for a running callback, so that a late interrupt can't hit the next page.
            interrupt.Dispose();
            reusable = !timeout.IsCancellationRequested;
        }
    }

    private V8ScriptEngine CreateEngine(string script)
    {
        var engine = new V8ScriptEngine();
        try
        {
            engine.AddHostObject("__pagesideLog", new Action<string, string>(Log));
            engine.Execute("server.js", script);
            return engine;
        }
        catch
        {
            engine.Dispose();
            throw;
        }
    }

    private void Log(string level, string message) =>
        _logger.Log(
            level switch { "error" => LogLevel.Error, "warn" => LogLevel.Warning, _ => LogLevel.Information },
            "{Message}",
            message);

    public void Dispose()
    {
        while (_idle.TryTake(out var idle))
        {
            idle.Engine.Dispose();
        }

        _slots.Dispose();
    }
}
