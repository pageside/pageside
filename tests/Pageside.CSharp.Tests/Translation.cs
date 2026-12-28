using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Pageside.CSharp.Generator;
using Pageside.Engine;

namespace Pageside.CSharp.Tests;

/// <summary>Runs C# both in .NET and as JavaScript.</summary>
internal static class Translation
{
    private const string Usings = """
        using System; using System.Collections.Generic; using System.Globalization; using System.Linq;
        using System.Net.Http; using System.Net.Http.Json; using System.Text.Json.Serialization; using System.Threading; using System.Threading.Tasks;
        using Pageside.CSharp; using static Pageside.CSharp.Markup; using static Pageside.CSharp.Reactive;

        """;

    private static readonly ImmutableArray<MetadataReference> s_references =
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))];

    /// <summary>What each public method in the class Test gives in .NET and in the browser.</summary>
    /// <param name="server">What answers when a method uses its HttpClient.</param>
    public static List<(string Method, string DotNet, string JavaScript)> Run(string code, CultureInfo culture, Func<HttpRequestMessage, HttpResponseMessage>? server = null)
    {
        var compilation = Compile(code);
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        var type = Assembly.Load(output.ToArray()).GetType("Test")!;

        var engine = CreateEngine(culture);
        using var http = new HttpClient(new Server(server)) { BaseAddress = new("https://app.test/") };
        AddHttp(engine, http);
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            return [.. type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(method =>
            {
                var (name, script) = Translate(compilation, method.Name, out var errors);
                return errors.Count > 0
                    ? (method.Name, "", string.Join("\n", errors))
                    : (method.Name,
                        Try(() => Text(method.Invoke(null, method.GetParameters().Length == 0 ? null : [http]))),
                        Try(() => Text(engine.Execute($"(() => {{ {script}\nreturn {name}() }})()"))));
            })];
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        static string Text(object? value) => value switch
        {
            Task<string> task => task.GetAwaiter().GetResult(),
            JsPromise { IsRejected: true } promise => throw new JsException(promise.Value),
            JsPromise { IsSettled: true } promise => Text(promise.Value),
            JsPromise => throw new InvalidOperationException("The promise waits for something that never happens."),
            Null => "",
            _ => Convert.ToString(value)!,
        };

        static string Try(Func<string> run)
        {
            try
            {
                return run();
            }
            catch (TargetInvocationException)
            {
                return "throws";
            }
            catch (JsException e)
            {
                // These are mistakes in the script, and not what a method throws.
                return Regex.IsMatch(e.Message, "^(Syntax|Reference|Type)Error") ? e.Details : "throws";
            }
        }
    }

    /// <summary>What is wrong with the method Run in the class Test.</summary>
    public static List<string> Errors(string code)
    {
        var compilation = Compile(code);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Translate(compilation, "Run", out var errors);
        return errors;
    }

    /// <summary>An engine with client/dotnet.js as <c>net</c>, set to a culture.</summary>
    public static JsEngine CreateEngine(CultureInfo culture)
    {
        var engine = new JsEngine();
        // The engine has no timers. Nothing here depends on how long they take.
        engine.Execute("globalThis.setTimeout = run => void Promise.resolve().then(run); globalThis.clearTimeout = () => {}");
        Load(engine, "dotnet", "net");

        using var output = new MemoryStream();
        using (var json = new Utf8JsonWriter(output))
        {
            CultureJson.Write(json, culture);
        }

        engine.Execute($"net.setCulture({Encoding.UTF8.GetString(output.ToArray())})");
        return engine;
    }

    private static void Load(JsEngine engine, string file, string name)
    {
        using var stream = typeof(View).Assembly.GetManifestResourceStream($"{file}.js")!;
        var library = new StreamReader(stream).ReadToEnd().Replace("import.meta.url", "''");
        var names = Regex.Matches(library, @"^export (?:const|let|(?:async )?function\*?) (\w+)", RegexOptions.Multiline).Select(m => m.Groups[1].Value);
        engine.Execute($"globalThis.{name} = (() => {{ {Regex.Replace(library, "^export ", "", RegexOptions.Multiline)}\nreturn {{ {string.Join(", ", names)} }} }})()");
    }

    /// <summary>Adds client/http.js as <c>$http</c>, and as much as it needs of what browsers have.</summary>
    private static void AddHttp(JsEngine engine, HttpClient http)
    {
        Load(engine, "http", "$http");
        engine.SetFunction("request", 4, a =>
        {
            using var request = new HttpRequestMessage(new(Runtime.ToStr(a[0])), Runtime.ToStr(a[1]))
            {
                Content = Runtime.IsNullish(a[2]) ? null
                    : new StringContent(Runtime.ToStr(a[2]), System.Net.Http.Headers.MediaTypeHeaderValue.Parse(Runtime.ToStr(a[3]))),
            };
            using var response = http.Send(request);
            return new JsArray(
                engine.Realm.ArrayPrototype,
                [(double)response.StatusCode, response.ReasonPhrase ?? "", new StreamReader(response.Content.ReadAsStream()).ReadToEnd()]);
        });
        engine.Execute("""
            globalThis.AbortController = class {
              signal = {
                aborted: false,
                stops: new Set(),
                addEventListener(_, stop) { this.stops.add(stop) },
                removeEventListener(_, stop) { this.stops.delete(stop) },
              }
              abort() {
                this.signal.aborted = true
                for (const stop of this.signal.stops) stop()
              }
            }
            globalThis.fetch = async (url, { method, body, headers, signal }) => {
              if (signal?.aborted) throw new Error('aborted')
              const [status, statusText, text] = request(method, url, body ?? null, headers['Content-Type'] ?? null)
              return { status, statusText, ok: status >= 200 && status < 300, text: async () => text }
            }
            """);
    }

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage>? answer) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => answer!(request);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer!(request));
    }

    private static CSharpCompilation Compile(string code) => CSharpCompilation.Create(
        $"Test{Guid.NewGuid():N}",
        [CSharpSyntaxTree.ParseText(Usings + code, new CSharpParseOptions(LanguageVersion.Preview))],
        s_references,
        new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static (string Name, string Script) Translate(CSharpCompilation compilation, string method, out List<string> errors)
    {
        var found = errors = [];
        var translator = new Translator(compilation, new Dictionary<string, Piece>(), (_, message) => found.Add(message));
        var result = translator.Single(compilation.GetTypeByMetadataName("Test")!.GetMembers(method).OfType<IMethodSymbol>().Single());
        Assert.False(translator.HasInvalidCode);
        return result;
    }
}
