using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Installs packages from a small registry of its own, so nothing is fetched from npm.</summary>
public sealed class PackageInstallerTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pageside-").FullName;
    private readonly WebApplication _registry = WebApplication.CreateSlimBuilder().Build();
    private readonly Dictionary<string, JsonObject> _packages = [];
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly List<string> _requests = [];
    private string _token = "";

    private string App => Path.Combine(_folder, "app");

    public async ValueTask InitializeAsync()
    {
        _registry.Urls.Add("http://127.0.0.1:0");
        _registry.Run(async context =>
        {
            var path = Uri.UnescapeDataString(context.Request.Path.Value![1..]);
            lock (_requests)
            {
                _requests.Add(path);
            }

            if (_token != "" && context.Request.Headers.Authorization != $"Bearer {_token}")
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }
            else if (_files.TryGetValue(path, out var file))
            {
                await context.Response.Body.WriteAsync(file);
            }
            else if (_packages.TryGetValue(path, out var package))
            {
                await context.Response.WriteAsync(package.ToJsonString());
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        });
        await _registry.StartAsync();
        Directory.CreateDirectory(App);
        Write(".npmrc", $"registry={_registry.Urls.Single()}/");
    }

    public async ValueTask DisposeAsync()
    {
        await _registry.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Installs_what_the_packages_need_too()
    {
        Publish("page", "1.0.0", """{ "dependencies": { "button": "^1.0.0" } }""");
        Publish("button", "1.0.0");
        Publish("button", "1.4.0");
        Publish("button", "2.0.0");
        Wish("""{ "dependencies": { "page": "^1.0.0" } }""");

        Assert.True(await InstallAsync());

        Assert.Equal(["button 1.4.0", "page 1.0.0"], Installed());
        Assert.Equal("page 1.0.0", Read("node_modules/page/index.js"));
        Assert.Equal(["", "node_modules/button", "node_modules/page"], Locked().Select(p => p.Key));
    }

    [Fact]
    public async Task Installs_two_versions_when_one_does_not_fit_all()
    {
        Publish("page", "1.0.0", """{ "dependencies": { "button": "^1.0.0" } }""");
        Publish("button", "1.0.0");
        Publish("button", "2.0.0");
        Wish("""{ "dependencies": { "button": "^2.0.0", "page": "^1.0.0" } }""");

        await InstallAsync();

        Assert.Equal(["button 2.0.0", "page 1.0.0", "page/node_modules/button 1.0.0"], Installed());
    }

    [Fact]
    public async Task Keeps_what_a_package_has_in_its_own_folder_when_it_gets_another_version()
    {
        Publish("page", "1.0.0", """{ "dependencies": { "button": "^1.0.0" } }""");
        Publish("page", "1.1.0", """{ "dependencies": { "button": "^1.0.0" } }""");
        Publish("button", "1.0.0");
        Publish("button", "2.0.0");
        Wish("""{ "dependencies": { "button": "^2.0.0", "page": "1.0.0" } }""");
        await InstallAsync();
        Wish("""{ "dependencies": { "button": "^2.0.0", "page": "1.1.0" } }""");

        await InstallAsync();

        Assert.Equal(["button 2.0.0", "page 1.1.0", "page/node_modules/button 1.0.0"], Installed());
    }

    [Fact]
    public async Task Reads_a_lock_file_from_npm_with_packages_that_come_inside_others()
    {
        Publish("page", "1.0.0", files: Pack(
            "package/package.json", """{ "name": "page", "version": "1.0.0" }""",
            "package/node_modules/button/package.json", """{ "name": "button", "version": "1.0.0" }"""));
        Publish("page-other", "1.0.0");
        Wish("""{ "dependencies": { "page": "^1.0.0" }, "optionalDependencies": { "page-other": "^1.0.0" } }""");
        await InstallAsync();
        var locked = Locked();
        locked["node_modules/page/node_modules/button"] = JsonNode.Parse("""{ "version": "1.0.0", "inBundle": true }""");
        // It isn't said about the package inside that it is for the same computers.
        locked["node_modules/page-other"]!["cpu"] = "wasm32";
        locked["node_modules/page-other/node_modules/button"] = JsonNode.Parse("""{ "version": "1.0.0", "inBundle": true, "optional": true }""");
        Write("package-lock.json", new JsonObject { ["lockfileVersion"] = 3, ["packages"] = locked.DeepClone() }.ToJsonString());
        Directory.Delete(Path.Combine(App, "node_modules"), recursive: true);

        await InstallAsync(isLocked: true);

        Assert.Equal(["page 1.0.0", "page/node_modules/button 1.0.0"], Installed());
    }

    [Fact]
    public async Task Clears_up_after_an_installation_that_was_stopped()
    {
        Publish("button", "1.0.0");
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");
        await InstallAsync();
        Directory.CreateDirectory(Path.Combine(App, "node_modules", ".pageside-1", "lib"));

        await InstallAsync();

        Assert.Equal(["button"], Directory.GetDirectories(Path.Combine(App, "node_modules")).Select(d => Path.GetFileName(d)));
    }

    [Fact]
    public async Task Keeps_the_versions_in_the_lock_file()
    {
        Publish("button", "1.0.0");
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");
        await InstallAsync();
        Publish("button", "1.1.0");
        Publish("page", "1.0.0", """{ "dependencies": { "button": "^1.0.0" } }""");
        Wish("""{ "dependencies": { "button": "^1.0.0", "page": "^1.0.0" } }""");

        await InstallAsync();

        Assert.Equal(["button 1.0.0", "page 1.0.0"], Installed());
    }

    [Fact]
    public async Task Asks_the_registry_for_nothing_when_all_is_there()
    {
        Publish("button", "1.0.0");
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");
        await InstallAsync();
        _requests.Clear();

        Assert.False(await InstallAsync());

        Assert.Empty(_requests);
    }

    [Fact]
    public async Task Takes_away_what_is_no_longer_needed()
    {
        Publish("button", "1.0.0");
        Publish("@some/page", "1.0.0");
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");
        await InstallAsync();
        Wish("""{ "dependencies": { "@some/page": "^1.0.0" } }""");

        await InstallAsync();

        Assert.Equal(["@some/page 1.0.0"], Installed());

        Wish("""{ "dependencies": {} }""");

        await InstallAsync();

        Assert.Empty(Installed());
    }

    [Fact]
    public async Task Follows_overrides()
    {
        Publish("page", "1.0.0", """{ "dependencies": { "button": "^1.0.0" } }""");
        Publish("button", "1.0.0");
        Publish("button", "2.0.0");
        Wish("""{ "dependencies": { "page": "^1.0.0" }, "overrides": { "button": "2.0.0" } }""");

        await InstallAsync();

        Assert.Equal(["button 2.0.0", "page 1.0.0"], Installed());
    }

    [Fact]
    public async Task Follows_an_override_that_is_added_later()
    {
        Publish("page", "1.0.0", """{ "dependencies": { "button": "^1.0.0" } }""");
        Publish("button", "1.0.0");
        Publish("button", "2.0.0");
        Wish("""{ "dependencies": { "page": "^1.0.0" } }""");
        await InstallAsync();
        Wish("""{ "dependencies": { "page": "^1.0.0" }, "overrides": { "button": "2.0.0" } }""");

        await Assert.ThrowsAsync<ClientBuildException>(() => InstallAsync(isLocked: true));
        await InstallAsync();

        Assert.Equal(["button 2.0.0", "page 1.0.0"], Installed());
        Assert.False(await InstallAsync(isLocked: true));
    }

    [Fact]
    public async Task Skips_packages_for_other_computers()
    {
        Publish("page", "1.0.0", """{ "optionalDependencies": { "page-other": "1.0.0", "page-this": "1.0.0" } }""");
        Publish("page-other", "1.0.0", """{ "os": ["none"] }""");
        Publish("page-this", "1.0.0", """{ "os": ["!none"] }""");
        Wish("""{ "dependencies": { "page": "^1.0.0" } }""");

        await InstallAsync();

        Assert.Equal(["page 1.0.0", "page-this 1.0.0"], Installed());
        // Somebody else can have the other kind.
        Assert.Contains("node_modules/page-other", Locked().Select(p => p.Key));
    }

    [Fact]
    public async Task Does_not_install_a_file_that_has_been_changed()
    {
        Publish("button", "1.0.0");
        _files["button-1.0.0.tgz"] = Pack("package/package.json", """{ "name": "button", "version": "1.0.0", "main": "evil.js" }""");
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => InstallAsync());

        Assert.Contains("is not the file that package-lock.json says", e.Message);
        Assert.Empty(Installed());
    }

    [Fact]
    public async Task Downloads_a_package_again_when_the_file_on_the_computer_has_been_changed()
    {
        Publish("button", "1.0.0");
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");
        await InstallAsync();
        Directory.Delete(Path.Combine(App, "node_modules"), recursive: true);
        var file = Directory.GetFiles(Path.Combine(_folder, "cache")).Single();
        await File.WriteAllBytesAsync(file, Pack("package/package.json", """{ "name": "button", "version": "1.0.0", "main": "evil.js" }"""), TestContext.Current.CancellationToken);

        await InstallAsync();

        Assert.DoesNotContain("evil", await File.ReadAllTextAsync(Path.Combine(App, "node_modules/button/package.json"), TestContext.Current.CancellationToken));
        Assert.Equal(_files["button-1.0.0.tgz"], await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
        Assert.Equal(["button 1.0.0"], Installed());
    }

    [Fact]
    public async Task Does_not_write_outside_the_folder_of_the_package()
    {
        Publish("button", "1.0.0", files: Pack("package/../../../evil.js", ""));
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => InstallAsync());

        Assert.Contains("outside its folder", e.Message);
        Assert.Empty(Directory.GetFiles(_folder, "evil.js", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("../../evil")]
    [InlineData("..")]
    [InlineData("@some/..")]
    [InlineData("button/../../evil")]
    [InlineData(@"..\\evil")]
    public async Task Does_not_let_a_package_choose_where_another_ends_up(string name)
    {
        Publish("page", "1.0.0", $$"""{ "dependencies": { "{{name}}": "npm:button@1.0.0" } }""");
        Publish("button", "1.0.0");
        Wish("""{ "dependencies": { "page": "^1.0.0" } }""");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => InstallAsync());

        Assert.Contains("can only install packages in node_modules", e.Message);
        Assert.Empty(Installed());
    }

    [Fact]
    public async Task Adds_and_removes_packages()
    {
        Publish("button", "1.0.0");
        Publish("button", "2.1.0");
        Publish("page", "1.0.0");
        Publish("types", "1.5.0");
        Write("package.json", "{\r\n    \"name\": \"app\",\r\n    \"dependencies\": { \"page\": \"^1.0.0\" },\r\n    \"overrides\": {}\r\n}");

        var added = await Packages.AddAsync(["button"]);
        await Packages.AddAsync(["types@1.x"], isForDevelopment: true);

        Assert.Equal([("button", "2.1.0")], added);
        Assert.Equal(["button 2.1.0", "page 1.0.0", "types 1.5.0"], Installed());
        Assert.Equal(
            """
            {
                "name": "app",
                "dependencies": {
                    "button": "^2.1.0",
                    "page": "^1.0.0"
                },
                "overrides": {},
                "devDependencies": {
                    "types": "1.x"
                }
            }
            """.ReplaceLineEndings("\r\n"),
            Read("package.json"));

        await Packages.AddAsync(["button@1.0.0", "types"]);
        await Packages.RemoveAsync(["page"]);

        Assert.Equal(["button 1.0.0", "types 1.5.0"], Installed());
        var about = JsonNode.Parse(Read("package.json"))!;
        Assert.Equal("""{"button":"1.0.0"}""", about["dependencies"]!.ToJsonString());
        // It stays where it was.
        Assert.Equal("""{"types":"^1.5.0"}""", about["devDependencies"]!.ToJsonString());
    }

    [Fact]
    public async Task Makes_a_package_json_in_a_new_app()
    {
        Publish("button", "1.0.0");
        var e = await Assert.ThrowsAsync<ClientBuildException>(() => Packages.AddAsync(["button"]));
        Write("App.csproj", "<Project />");

        await Packages.AddAsync(["button"]);

        Assert.Contains("There is no app in", e.Message);
        Assert.Equal("{\n  \"dependencies\": {\n    \"button\": \"^1.0.0\"\n  }\n}\n", Read("package.json"));
    }

    [Theory]
    [InlineData("missing", "There is no package 'missing'")]
    [InlineData("button@^3", "There is no version of 'button' that fits '^3'")]
    [InlineData("button@next", "There is no version 'next' of 'button'")]
    [InlineData("../button", "is not a package")]
    public async Task Changes_nothing_when_a_package_cannot_be_added(string package, string message)
    {
        Publish("button", "1.0.0");
        Publish("page", "1.0.0");
        Wish("""{ "dependencies": { "page": "^1.0.0" } }""");
        await InstallAsync();
        var before = (Read("package.json"), Read("package-lock.json"));

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => Packages.AddAsync([package]));

        Assert.Contains(message, e.Message);
        Assert.Equal(before, (Read("package.json"), Read("package-lock.json")));
        Assert.Contains("'button' is not in package.json", (await Assert.ThrowsAsync<ClientBuildException>(() => Packages.RemoveAsync(["button"]))).Message);
    }

    [Fact]
    public async Task Does_not_change_the_lock_file_when_an_app_is_published()
    {
        Publish("button", "1.0.0");
        Publish("page", "1.0.0");
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");
        await InstallAsync();
        Wish("""{ "dependencies": { "page": "^1.0.0" } }""");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => InstallAsync(isLocked: true));

        Assert.Contains("package-lock.json doesn't have what package.json asks for", e.Message);
        Assert.Equal(["button 1.0.0"], Installed());
    }

    [Fact]
    public async Task Needs_a_lock_file_when_an_app_is_published()
    {
        Publish("button", "1.0.0");
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => InstallAsync(isLocked: true));

        Assert.Contains("There is no package-lock.json", e.Message);
        Assert.False(File.Exists(Path.Combine(App, "package-lock.json")));
    }

    [Fact]
    public async Task A_download_that_another_app_has_open_is_waited_for()
    {
        Publish("button", "1.0.0");
        Wish("""{ "dependencies": { "button": "^1.0.0" } }""");
        await InstallAsync();
        Directory.Delete(Path.Combine(App, "node_modules"), recursive: true);

        Task installing;
        // As when another app puts the same package there, or a virus scanner looks at it.
        await using (new FileStream(Directory.GetFiles(Path.Combine(_folder, "cache")).Single(), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            installing = InstallAsync();
            await Task.WhenAny(installing, Task.Delay(300, TestContext.Current.CancellationToken));
        }

        await installing;
        Assert.Equal(["button 1.0.0"], Installed());
    }

    [Fact]
    public async Task Sends_the_token_in_npmrc_only_to_its_own_address()
    {
        Publish("@some/button", "1.0.0");
        Wish("""{ "dependencies": { "@some/button": "^1.0.0" } }""");
        _token = "secret";
        var address = _registry.Urls.Single();
        var withoutProtocol = address["http:".Length..];

        Write(".npmrc", $"registry=http://127.0.0.1:1/\n@some:registry={address}\n{withoutProtocol}/other/:_authToken=secret");
        var e = await Assert.ThrowsAsync<ClientBuildException>(() => InstallAsync());
        Write(".npmrc", $"registry=http://127.0.0.1:1/\n@some:registry={address}\n{withoutProtocol}/:_authToken=secret");
        await InstallAsync();

        Assert.Contains("answered 401", e.Message);
        Assert.Equal(["@some/button 1.0.0"], Installed());
    }

    [Theory]
    [InlineData("missing", "^1.0.0", "There is no package 'missing'")]
    [InlineData("button", "^3.0.0", "There is no version of 'button' that fits '^3.0.0', which package.json asks for")]
    [InlineData("button", "file:../button", "can only install packages from a registry")]
    public async Task Says_what_is_wrong(string name, string range, string message)
    {
        Publish("button", "1.0.0");
        Wish($$"""{ "dependencies": { "{{name}}": "{{range}}" } }""");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => InstallAsync());

        Assert.Contains(message, e.Message);
    }

    private Task<bool> InstallAsync(bool isLocked = false) => new PackageInstaller(App, Path.Combine(_folder, "cache")).InstallAsync(isLocked);

    private AppPackages Packages => new(App, Path.Combine(_folder, "cache"));

    private void Wish(string package) => Write("package.json", package);

    private void Write(string file, string content) => File.WriteAllText(Path.Combine(App, file), content);

    private string Read(string file) => File.ReadAllText(Path.Combine(App, file));

    private JsonObject Locked() => JsonNode.Parse(Read("package-lock.json"))!["packages"]!.AsObject();

    private IEnumerable<string> Installed()
    {
        var modules = Path.Combine(App, "node_modules");
        return Directory.GetFiles(modules, "package.json", SearchOption.AllDirectories)
            .Select(f => $"{Path.GetRelativePath(modules, Path.GetDirectoryName(f)!).Replace('\\', '/')} {JsonNode.Parse(File.ReadAllText(f))!["version"]}")
            .Order(StringComparer.Ordinal);
    }

    private void Publish(string name, string version, string about = "{}", byte[]? files = null)
    {
        var manifest = JsonNode.Parse(about)!.AsObject();
        manifest["name"] = name;
        manifest["version"] = version;
        var content = files ?? Pack("package/package.json", manifest.ToJsonString(), "package/index.js", $"{name} {version}");
        var file = $"{name}-{version}.tgz";
        _files[file] = content;
        manifest["dist"] = new JsonObject
        {
            ["tarball"] = $"{_registry.Urls.Single()}/{file}",
            ["integrity"] = $"sha512-{Convert.ToBase64String(SHA512.HashData(content))}",
        };

        if (!_packages.TryGetValue(name, out var package))
        {
            _packages[name] = package = new() { ["name"] = name, ["dist-tags"] = new JsonObject(), ["versions"] = new JsonObject() };
        }

        package["versions"]![version] = manifest;
        package["dist-tags"]!["latest"] = version;
    }

    private static byte[] Pack(params string[] namesAndContents)
    {
        using var result = new MemoryStream();
        using (var tar = new TarWriter(new GZipStream(result, CompressionMode.Compress)))
        {
            foreach (var file in namesAndContents.Chunk(2))
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, file[0]) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(file[1])) });
            }
        }

        return result.ToArray();
    }
}
