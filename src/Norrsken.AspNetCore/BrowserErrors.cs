using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Norrsken;

/// <summary>Writes errors from the users' browsers in the app's log. The class is the category there.</summary>
internal sealed class BrowserErrors(ILogger<BrowserErrors> logger)
{
    /// <summary>What the script sends is always shorter.</summary>
    private const int MaxBytes = 48 * 1024;

    /// <summary>Anyone can send errors, and one that all users get is enough to see some of the times.</summary>
    private const int MaxPerMinute = 100;

    /// <summary>
    /// Listens before the page's own JavaScript starts, since scripts of this kind run in the order that they are in. It tells
    /// about scripts and styles that don't load too. Only what comes from the app is sent, since extensions in the browser and
    /// scripts from others have errors that the app can't do anything about.
    /// </summary>
    public static PageAsset Script { get; } = new("errors", "js", """
        const sent = new Set()
        function send(message, stack = '', from = stack) {
          if (sent.size > 9 || sent.has(message) || from && !from.includes(location.origin)) return
          sent.add(message)
          fetch(new URL('errors', import.meta.url), {
            method: 'POST',
            keepalive: true,
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
              message: message.slice(0, 1000),
              stack: (stack.startsWith(message) ? stack.slice(message.length) : stack).trim().slice(0, 5000),
              path: location.pathname.slice(0, 1000),
            }),
          }).catch(() => {})
        }
        const missing = url => send(`Couldn't load ${url}`, '', url)
        addEventListener('error', ({ target, error, message, filename }) => {
          if (target === window) send(String(error ?? message), error?.stack, error?.stack || filename)
          else if (target.localName === 'script') missing(target.src)
          else if (target.rel === 'stylesheet') missing(target.href)
        }, true)
        addEventListener('unhandledrejection', ({ reason }) => send(String(reason), reason?.stack))
        // Styles can have failed before scripts of this kind run, and may still be on their way then. One that failed can look
        // like an empty one.
        addEventListener('load', () => document.querySelectorAll('link[rel=stylesheet][href^="/norrsken/"]')
          .forEach(style => style.sheet?.cssRules.length || missing(style.href)))
        """);

    private readonly Lock _lock = new();
    private long _minute;
    private int _count;

    /// <summary>Whether the app wants to know about them.</summary>
    public bool IsMapped { get; set; }

    public async Task<IResult> ReceiveAsync(HttpContext context)
    {
        if (!ServerCall.IsFromApp(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!context.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        if (await ReadAsync(context) is not { Message: { } message } error)
        {
            return Results.StatusCode(StatusCodes.Status400BadRequest);
        }

        if (!CanLog())
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        logger.LogError(
            "{Message}{Stack}\n   on {Path} in {Browser}",
            Clean(message), Clean($"\n{error.Stack}"), Clean(error.Path), Clean(context.Request.Headers.UserAgent));
        return Results.NoContent();
    }

    private static async Task<BrowserError?> ReadAsync(HttpContext context)
    {
        var body = new byte[MaxBytes];
        var length = await context.Request.Body.ReadAtLeastAsync(body, MaxBytes, throwOnEndOfStream: false, context.RequestAborted);
        try
        {
            // One that is too long isn't whole here.
            return JsonSerializer.Deserialize<BrowserError>(body.AsSpan(0, length), JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private bool CanLog()
    {
        lock (_lock)
        {
            var minute = Environment.TickCount64 / 60_000;
            (_minute, _count) = (minute, minute == _minute ? _count + 1 : 1);
            if (_count == MaxPerMinute + 1)
            {
                logger.LogWarning("There are more than {MaxPerMinute} errors from browsers. The rest of this minute are left out.", MaxPerMinute);
            }

            return _count <= MaxPerMinute;
        }
    }

    /// <summary>
    /// Text that looks like what it is in a log. New lines start with spaces, so that nobody can write something that seems to
    /// be from the app.
    /// </summary>
    private static string Clean(string? text) => string.Join(
        "\n   ",
        (text ?? "").Split('\n').Select(line => string.Concat(line.Select(c => char.IsControl(c) ? ' ' : c)).Trim())).TrimEnd();

    private sealed record BrowserError(string? Message, string? Stack, string? Path);
}
