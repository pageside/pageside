using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pageside.Build;

namespace Pageside;

/// <summary>
/// Has the build of the pages. A published app has one that is ready. During development the pages are built when the app starts
/// and each time that one of their files is saved, and open pages in the browser are told.
/// </summary>
internal sealed class ClientBuilds(
    IWebHostEnvironment environment, IHostApplicationLifetime lifetime, PageRenderer renderer, ILogger<ClientBuilds> logger)
    : BackgroundService, IStartupFilter
{
    private readonly string _published = Path.Combine(environment.ContentRootPath, ClientBuild.Folder);
    private readonly Dictionary<string, byte[]> _files = [];
    private volatile TaskCompletionSource<ClientVersion> _current = NewVersion();

    private bool IsDevelopment =>
        environment.IsDevelopment() && !Directory.Exists(_published) && File.Exists(Path.Combine(environment.ContentRootPath, "package.json"));

    /// <summary>Waits for a build that is going on, so that a page never comes from files that have been changed.</summary>
    public Task<ClientVersion> GetAsync(CancellationToken cancellationToken) => _current.Task.WaitAsync(cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!IsDevelopment)
        {
            var published = Directory.Exists(_published) ? ClientBuild.Load(_published) : null;
            _current.SetResult(published is not null
                ? new("", published, Error: null)
                : new("", Build: null, environment.IsDevelopment()
                    ? $"There is no package.json in '{environment.ContentRootPath}'. The pages are built with the npm packages in it."
                    : $"There is no client build in '{_published}'. It is made by 'dotnet publish'. While you develop, the environment has to be Development."));
            if (published is not null)
            {
                await renderer.WarmUpAsync(published.Server, published.Pages.Keys, stoppingToken);
            }

            return;
        }

        var builder = new ClientBuilder(environment.ContentRootPath, isDevelopment: true);
        using var watcher = new Watcher(environment.ContentRootPath);
        await using var types = new TypeErrors(environment.ContentRootPath, logger);
        var packages = new Vulnerabilities(environment.ContentRootPath, logger);
        try
        {
            while (true)
            {
                var version = await BuildAsync(builder);
                watcher.Watch(builder.Sources);
                _current.SetResult(version);
                if (version.Build is not null)
                {
                    types.Check();
                    packages.Check(stoppingToken);
                }

                await watcher.WaitAsync(stoppingToken);
                _current = version.Next;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is stopping.
        }
    }

    private async Task<ClientVersion> BuildAsync(ClientBuilder builder)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            var build = await builder.BuildAsync();
            lock (_files)
            {
                // Older files are kept, for pages that are open.
                foreach (var (name, content) in build.Files)
                {
                    _files[name] = content;
                }
            }

            logger.LogInformation("The pages were built in {Time} ms.", clock.ElapsedMilliseconds);
            return new(Hash([.. build.Server.Select(s => s.Source), .. build.Files.Keys.Order(StringComparer.Ordinal), .. build.Pages.Values.Select(p => p.Version ?? "")]), build, Error: null);
        }
        catch (Exception e)
        {
            var error = e is ClientBuildException ? e.Message : e.ToString();
            logger.LogError("The pages could not be built. {Error}", error);
            return new(Hash([error]), Build: null, error);
        }
    }

    private static string Hash(IEnumerable<string> texts) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(texts))))[..10];

    private static TaskCompletionSource<ClientVersion> NewVersion() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Answers browsers during development. A published app has its files in a folder, which UsePageside takes care of.</summary>
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        if (IsDevelopment)
        {
            app.Use((context, next) => context.Request.Path.StartsWithSegments(ClientBuild.RequestPath, out var rest)
                ? AnswerAsync(context, rest.Value!.TrimStart('/'), next)
                : next(context));
        }

        next(app);
    };

    private Task AnswerAsync(HttpContext context, string name, RequestDelegate next)
    {
        switch (name)
        {
            case "changes":
                return SendChangesAsync(context);
            case "changes.js":
                context.Response.ContentType = "text/javascript; charset=utf-8";
                return context.Response.WriteAsync(s_script.Value);
        }

        byte[]? file;
        lock (_files)
        {
            file = _files.GetValueOrDefault(name);
        }

        if (file is null)
        {
            return next(context);
        }

        context.Response.ContentType = s_types.TryGetContentType(name, out var type) ? type : "application/octet-stream";
        // The name has a hash of the content.
        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return context.Response.Body.WriteAsync(file).AsTask();
    }

    private static readonly FileExtensionContentTypeProvider s_types = new();

    private static readonly Lazy<string> s_script = new(() =>
    {
        using var reader = new StreamReader(typeof(ClientBuilds).Assembly.GetManifestResourceStream("changes.js")!);
        return reader.ReadToEnd();
    });

    /// <summary>Tells a page what its files are each time they have changed, for as long as it is open.</summary>
    private async Task SendChangesAsync(HttpContext context)
    {
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
        // The browser asks again with the last id when the app has been started again.
        var last = context.Request.Headers["Last-Event-ID"].FirstOrDefault() ?? context.Request.Query["since"];
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            await context.Response.Body.FlushAsync(stopped.Token);
            var version = await GetAsync(stopped.Token);
            while (true)
            {
                if (version.Id != last)
                {
                    last = version.Id;
                    var files = version.Build?.Pages.GetValueOrDefault(context.Request.Query["page"].ToString());
                    var change = new
                    {
                        version.Error,
                        files?.Version,
                        Script = files?.Script is { } script ? PageFiles.Url(script.File) : null,
                        Islands = version.Build?.Islands.ToDictionary(i => i.Key, i => PageFiles.Url(i.Value.File)),
                        Styles = files?.Styles.Select(PageFiles.Url),
                    };
                    await context.Response.WriteAsync($"id: {last}\ndata: {JsonSerializer.Serialize(change, JsonSerializerOptions.Web)}\n\n", stopped.Token);
                    await context.Response.Body.FlushAsync(stopped.Token);
                }

                version = await version.Next.Task.WaitAsync(stopped.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // The page was closed, or the app is stopping.
        }
    }

    /// <summary>One of the builds, or what was wrong.</summary>
    /// <param name="Id">Is the same for builds that are the same.</param>
    /// <param name="Build">What the pages were built to.</param>
    /// <param name="Error">Why there is no build.</param>
    internal sealed record ClientVersion(string Id, ClientBuild? Build, string? Error)
    {
        /// <summary>Has a value when the files have changed and been built again.</summary>
        public TaskCompletionSource<ClientVersion> Next { get; } = NewVersion();

        /// <summary>What a document needs in its head to hear about changes. Nothing in a published app.</summary>
        /// <param name="page">Name of the page, or null when the document only says what is wrong.</param>
        public string TagsFor(string? page)
        {
            if (Id == "")
            {
                return "";
            }

            var about = page is null ? "" : $"&page={Uri.EscapeDataString(page)}&version={Build?.Pages[page].Version}";
            return $"<script type=\"module\" src=\"{HtmlEncoder.Default.Encode($"{ClientBuild.RequestPath}/changes.js?since={Id}{about}")}\"></script>";
        }
    }

    /// <summary>Tells when a file that the pages are built from has changed.</summary>
    private sealed class Watcher : IDisposable
    {
        private readonly Channel<bool> _changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
        private readonly Dictionary<string, FileSystemWatcher> _watchers = [];
        private readonly string _root;
        private readonly string _pages;

        public Watcher(string root)
        {
            _root = Files.WithoutLinks(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
            _pages = Path.Combine(_root, "Pages");
            if (Directory.Exists(_pages))
            {
                Add(_pages, "*").IncludeSubdirectories = true;
            }

            Add(root, "package.json");
            Add(root, PostCss.ConfigPattern);
        }

        /// <summary>Pages can import from anywhere, so the files are known when they have been built.</summary>
        public void Watch(IEnumerable<string> files)
        {
            foreach (var file in files.Select(Path.GetFullPath))
            {
                var folder = Path.GetDirectoryName(file)!;
                // The app itself can write to files that are beside package.json, such as a database.
                var filter = folder == _root ? Path.GetFileName(file) : "*";
                if (!_watchers.ContainsKey($"{folder}/{filter}") && !file.StartsWith($"{_pages}{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && Directory.Exists(folder))
                {
                    Add(folder, filter);
                }
            }
        }

        public async Task WaitAsync(CancellationToken cancellationToken)
        {
            await _changes.Reader.ReadAsync(cancellationToken);
            // An editor can write a file in steps, and change several files at once.
            do
            {
                await Task.Delay(30, cancellationToken);
            }
            while (_changes.Reader.TryRead(out _));
        }

        private FileSystemWatcher Add(string folder, string filter)
        {
            var watcher = _watchers[$"{folder}/{filter}"] = new FileSystemWatcher(folder, filter);
            void Change(object sender, FileSystemEventArgs e) => _changes.Writer.TryWrite(true);
            watcher.Changed += Change;
            watcher.Created += Change;
            watcher.Deleted += Change;
            watcher.Renamed += Change;
            watcher.EnableRaisingEvents = true;
            return watcher;
        }

        public void Dispose()
        {
            foreach (var watcher in _watchers.Values)
            {
                watcher.Dispose();
            }
        }
    }

    /// <summary>Looks for errors in the types beside the build, since a page can be shown in spite of them.</summary>
    private sealed class TypeErrors(string root, ILogger logger) : IAsyncDisposable
    {
        private CancellationTokenSource _stop = new();
        private Task _check = Task.CompletedTask;
        private string _last = "";

        public void Check()
        {
            _stop.Cancel();
            _stop = new();
            _check = CheckAsync(_check, _stop.Token);
        }

        private async Task CheckAsync(Task previous, CancellationToken cancellationToken)
        {
            await previous;
            try
            {
                var errors = await TypeCheck.RunAsync(root, cancellationToken);
                if (errors != _last)
                {
                    _last = errors;
                    if (errors == "")
                    {
                        logger.LogInformation("The errors in the types are gone.");
                    }
                    else
                    {
                        logger.LogWarning("There are errors in the types.\n{Errors}", errors);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Something was saved in the meantime.
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "The types could not be checked.");
            }
        }

        /// <summary>When the app has stopped, nothing that it started has its files open.</summary>
        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            await _check;
        }
    }

    /// <summary>Looks for known vulnerabilities in the npm packages when the app starts, and when it gets other packages.</summary>
    private sealed class Vulnerabilities(string root, ILogger logger)
    {
        private DateTime _checked;

        public void Check(CancellationToken cancellationToken)
        {
            var changed = File.GetLastWriteTimeUtc(Path.Combine(root, "package-lock.json"));
            if (changed != _checked)
            {
                _checked = changed;
                _ = CheckAsync(cancellationToken);
            }
        }

        private async Task CheckAsync(CancellationToken cancellationToken)
        {
            try
            {
                var (vulnerabilities, errors) = await Audit.RunAsync(root, cancellationToken);
                if (vulnerabilities.Count > 0)
                {
                    logger.LogWarning("There are known vulnerabilities in the npm packages.\n{Vulnerabilities}", string.Join('\n', vulnerabilities));
                }

                foreach (var error in errors)
                {
                    logger.LogInformation("{Error}", error);
                }
            }
            catch (OperationCanceledException)
            {
                // The app is stopping.
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "The npm packages could not be checked for vulnerabilities.");
            }
        }
    }
}
