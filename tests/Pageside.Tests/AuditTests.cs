using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Asks two small registries about vulnerabilities, so nothing is sent to npm.</summary>
public sealed class AuditTests : IAsyncLifetime
{
    private readonly string _app = Directory.CreateTempSubdirectory("pageside-").FullName;
    private readonly WebApplication _registry = WebApplication.CreateSlimBuilder().Build();
    private readonly Dictionary<string, string> _answers = new() { ["public"] = "{}", ["private"] = "{}" };
    private readonly Dictionary<string, JsonNode> _questions = [];

    public async ValueTask InitializeAsync()
    {
        _registry.Urls.Add("http://127.0.0.1:0");
        _registry.MapPost("/{name}/-/npm/v1/security/advisories/bulk", async (string name, HttpRequest request) =>
        {
            _questions[name] = (await JsonNode.ParseAsync(request.Body))!;
            return _answers.TryGetValue(name, out var answer) ? Results.Text(answer, "application/json") : Results.NotFound();
        });
        await _registry.StartAsync();
        Write(".npmrc", $"registry={_registry.Urls.Single()}/public/\n@own:registry={_registry.Urls.Single()}/private/");
    }

    public async ValueTask DisposeAsync()
    {
        await _registry.DisposeAsync();
        Directory.Delete(_app, recursive: true);
    }

    [Fact]
    public async Task Finds_the_versions_that_have_a_vulnerability_and_shows_the_worst_first()
    {
        Lock(("node_modules/button", "1.0.0"), ("node_modules/page", "2.0.0"), ("node_modules/page/node_modules/button", "1.2.0"));
        _answers["public"] = """
            {
              "button": [{ "severity": "low", "title": "Too\n round", "vulnerable_versions": "<1.1.0", "url": "https://example.com/1" }],
              "page": [{ "severity": "high", "title": "Too long.", "vulnerable_versions": ">=2.0.0 <2.0.1", "url": "https://example.com/2" }]
            }
            """;

        var (vulnerabilities, errors) = await AskAsync();

        Assert.Equal(
            [
                "page 2.0.0 has a known vulnerability (high): Too long. It is in the versions >=2.0.0 <2.0.1. https://example.com/2",
                "button 1.0.0 has a known vulnerability (low): Too round. It is in the versions <1.1.0. https://example.com/1",
            ],
            vulnerabilities.Select(v => v.ToString()));
        Assert.Empty(errors);
        Assert.Equal("""{"button":["1.0.0","1.2.0"],"page":["2.0.0"]}""", _questions["public"].ToJsonString());
    }

    [Fact]
    public async Task Only_tells_a_registry_about_its_own_packages()
    {
        Lock(("node_modules/button", "1.0.0"), ("node_modules/@own/secret", "1.0.0"));

        await AskAsync();

        Assert.Equal("""{"button":["1.0.0"]}""", _questions["public"].ToJsonString());
        Assert.Equal("""{"@own/secret":["1.0.0"]}""", _questions["private"].ToJsonString());
    }

    [Theory]
    [InlineData(null, "answered 404")]
    [InlineData("<html>", "could not be asked")]
    [InlineData("""{ "@own/secret": 1 }""", "answered something else")]
    public async Task A_registry_without_an_answer_does_not_hide_what_another_one_says(string? answer, string error)
    {
        Lock(("node_modules/button", "1.0.0"), ("node_modules/@own/secret", "1.0.0"));
        _answers["public"] = """{ "button": [{ "severity": "low", "title": "Too round", "vulnerable_versions": "*", "url": "https://example.com" }] }""";
        _answers.Remove("private");
        if (answer is not null)
        {
            _answers["private"] = answer;
        }

        var (vulnerabilities, errors) = await AskAsync();

        Assert.Equal("button", Assert.Single(vulnerabilities).Package);
        Assert.Contains(error, Assert.Single(errors));
    }

    [Fact]
    public async Task Does_not_ask_when_there_are_no_packages()
    {
        Assert.Empty((await AskAsync()).Vulnerabilities);
        Assert.Empty(_questions);
    }

    private Task<AuditResult> AskAsync() => Audit.RunAsync(_app, TestContext.Current.CancellationToken);

    private void Lock(params (string Path, string Version)[] packages) => Write("package-lock.json", new JsonObject
    {
        ["packages"] = new JsonObject(packages.Select(p => KeyValuePair.Create(p.Path, (JsonNode?)new JsonObject { ["version"] = p.Version })).Prepend(new("", new JsonObject()))),
    }.ToJsonString());

    private void Write(string file, string content) => File.WriteAllText(Path.Combine(_app, file), content);
}
