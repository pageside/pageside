using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>Gets packages from npm's registry, or from the ones that .npmrc has.</summary>
internal sealed partial class Registry
{
    private const string Npm = "https://registry.npmjs.org/";

    private static readonly HttpClient s_client = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });

    private readonly Dictionary<string, string> _settings = [];
    private readonly ConcurrentDictionary<string, Task<JsonObject>> _packages = new();
    private readonly string _cache;

    /// <param name="folder">The folder of the app. Its .npmrc goes before the user's own.</param>
    /// <param name="cache">Where to keep the packages, if it isn't in <see cref="CacheFolder"/>.</param>
    public Registry(string folder, string? cache = null)
    {
        _cache = cache ?? Path.Combine(CacheFolder, "packages");
        foreach (var directory in new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folder })
        {
            var path = Path.Combine(directory, ".npmrc");
            foreach (var line in File.Exists(path) ? File.ReadAllLines(path) : [])
            {
                if (Setting().Match(line) is { Success: true } setting)
                {
                    _settings[setting.Groups[1].Value] = Variable().Replace(
                        setting.Groups[2].Value.Trim('"'), m => Environment.GetEnvironmentVariable(m.Groups[1].Value) ?? m.Value);
                }
            }
        }
    }

    /// <summary>Where what has been downloaded is kept, for all apps of the user.</summary>
    public static string CacheFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify) is { Length: > 0 } folder
            ? folder : Path.GetTempPath(),
        "Pageside");

    /// <summary>Returns what the registry has about all versions of a package.</summary>
    public Task<JsonObject> GetAsync(string name) => _packages.GetOrAdd(name, async name =>
    {
        using var request = Request(AddressOf(name) + name.Replace("/", "%2f"));
        // The short form, with only what is needed to install.
        request.Headers.Accept.ParseAdd("application/vnd.npm.install-v1+json");
        using var response = await SendAsync(request, name);
        return JsonNode.Parse(await response.Content.ReadAsStreamAsync())!.AsObject();
    });

    /// <summary>Returns the content of a package, which is what the lock file says.</summary>
    /// <param name="name">Name of the package.</param>
    /// <param name="url">Where it is, according to the lock file.</param>
    /// <param name="integrity">The hash of its content.</param>
    public async Task<byte[]> DownloadAsync(string name, string url, string integrity)
    {
        var hash = integrity.Split(' ').FirstOrDefault(i => i.StartsWith("sha512-", StringComparison.Ordinal))?["sha512-".Length..]
            ?? throw new ClientBuildException($"'{name}' has no SHA-512 hash in package-lock.json, so it can't be checked.");
        var path = Path.Combine(_cache, $"{Convert.ToHexStringLower(Convert.FromBase64String(hash))}.tgz");
        // Somebody may have written to it since it was downloaded, or the disk may be damaged. Then it is downloaded again.
        if (File.Exists(path) && await ReadAsync(path) is var known && IsRight(known))
        {
            return known;
        }

        // The lock file has npm's address no matter where the package came from, so that everyone can use it.
        using var request = Request(url.StartsWith(Npm, StringComparison.Ordinal) ? AddressOf(name) + url[Npm.Length..] : url);
        using var response = await SendAsync(request, name);
        var content = await response.Content.ReadAsByteArrayAsync();
        if (!IsRight(content))
        {
            throw new ClientBuildException($"'{url}' is not the file that package-lock.json says. Somebody may have changed it.");
        }

        Directory.CreateDirectory(_cache);
        Files.Write(path, content);
        return content;

        bool IsRight(byte[] file) => Convert.ToBase64String(SHA512.HashData(file)) == hash;

        static async Task<byte[]> ReadAsync(string path)
        {
            await using var file = Files.Open(path);
            using var content = new MemoryStream();
            await file.CopyToAsync(content);
            return content.ToArray();
        }
    }

    /// <summary>Asks what is known to be wrong in packages.</summary>
    /// <param name="address">The registry to ask.</param>
    /// <param name="packages">The packages, with their versions.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <returns>A list for each package that there is something about.</returns>
    public async Task<JsonObject> GetAdvisoriesAsync(string address, ILookup<string, string> packages, CancellationToken cancellationToken)
    {
        using var request = Request($"{address}-/npm/v1/security/advisories/bulk");
        request.Method = HttpMethod.Post;
        request.Content = JsonContent.Create(packages.ToDictionary(p => p.Key, p => p.ToArray()));
        // The app can be built without an answer, so there is no reason to wait for long.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var response = await s_client.SendAsync(request, stop.Token);
            return response.IsSuccessStatusCode
                ? JsonNode.Parse(await response.Content.ReadAsStringAsync(stop.Token)) as JsonObject ?? []
                : throw new ClientBuildException($"{address} answered {(int)response.StatusCode} when it was asked about vulnerabilities.");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || e is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new ClientBuildException($"{address} could not be asked about vulnerabilities. {(e is OperationCanceledException ? "It didn't answer in time." : e.Message)}");
        }
    }

    /// <summary>Which registry a package comes from.</summary>
    public string AddressOf(string name)
    {
        var scope = name.StartsWith('@') ? name[..name.IndexOf('/')] : null;
        var registry = (scope is null ? null : _settings.GetValueOrDefault($"{scope}:registry")) ?? _settings.GetValueOrDefault("registry") ?? Npm;
        return registry.EndsWith('/') ? registry : $"{registry}/";
    }

    private HttpRequestMessage Request(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        // A token is for an address and everything below it, and is written without https: in .npmrc.
        var address = url[(url.IndexOf(':') + 1)..];
        foreach (var (key, value) in _settings)
        {
            const string token = ":_authToken";
            if (key.EndsWith(token, StringComparison.Ordinal) && address.StartsWith($"{key[..^token.Length].TrimEnd('/')}/", StringComparison.Ordinal))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", value);
            }
        }

        return request;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, string name)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var response = await s_client.SendAsync(attempt == 1 ? request : Copy(request));
                if (response.IsSuccessStatusCode)
                {
                    return response;
                }

                response.Dispose();
                if (attempt == 3 || response.StatusCode is < HttpStatusCode.InternalServerError and not HttpStatusCode.TooManyRequests)
                {
                    throw new ClientBuildException(response.StatusCode == HttpStatusCode.NotFound
                        ? $"There is no package '{name}' at {request.RequestUri}."
                        : $"'{name}' could not be downloaded. {request.RequestUri} answered {(int)response.StatusCode}.");
                }
            }
            // It is canceled when there is no answer in time.
            catch (Exception e) when (attempt == 3 && e is (HttpRequestException or TaskCanceledException))
            {
                throw new ClientBuildException($"'{name}' could not be downloaded from {request.RequestUri}. {e.Message}");
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                // The network can be back in a moment.
            }

            await Task.Delay(TimeSpan.FromSeconds(attempt));
        }
    }

    /// <summary>A request can only be sent once.</summary>
    private static HttpRequestMessage Copy(HttpRequestMessage request)
    {
        var copy = new HttpRequestMessage(request.Method, request.RequestUri);
        foreach (var (name, values) in request.Headers)
        {
            copy.Headers.TryAddWithoutValidation(name, values);
        }

        return copy;
    }

    [GeneratedRegex(@"^\s*([^#;=\s][^=]*?)\s*=\s*(.*?)\s*$")]
    private static partial Regex Setting();

    [GeneratedRegex(@"\$\{([^}]+)\}")]
    private static partial Regex Variable();
}
