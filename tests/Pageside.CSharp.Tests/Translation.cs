using System.Collections.Concurrent;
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

    /// <summary>Many tests use the same functions.</summary>
    private static readonly ConcurrentDictionary<string, Script> s_libraries = [];

    /// <summary>What each public method in the class Test gives in .NET and in the browser.</summary>
    /// <param name="server">What answers when a method uses its HttpClient.</param>
    public static List<(string Method, string DotNet, string JavaScript)> Run(string code, CultureInfo culture, Func<HttpRequestMessage, HttpResponseMessage>? server = null)
    {
        var compilation = Compile(code);
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        var type = Assembly.Load(output.ToArray()).GetType("Test")!;

        var engine = CreateEngine();
        using var http = new HttpClient(new Server(server)) { BaseAddress = new("https://app.test/") };
        AddFetch(engine, http);
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            return [.. type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(method =>
            {
                var (name, script) = Translate(compilation, method.Name, out var errors);
                AddLibraries(engine, script, culture);
                return errors.Count > 0
                    ? (method.Name, "", string.Join("\n", errors))
                    : (method.Name,
                        Try(() => Text(method.Invoke(null, method.GetParameters().Length == 0 ? null : [http]))),
                        Try(() => Text(Finish(engine, $"(() => {{ {script}\nreturn {name}() }})()"))));
            })];
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        static string Text(object? value) => value switch
        {
            Task<string> task => task.GetAwaiter().GetResult(),
            Null => "",
            _ => Convert.ToString(value)!,
        };

        // What a promise becomes is there when the first script has ended, since nothing here has to wait for something else.
        static object? Finish(JsEngine engine, string code)
        {
            engine.Execute($"globalThis.$end = undefined; (async () => {code})().then(value => $end = {{ value }}, error => $end = {{ error }})");
            return engine.Execute("""
                if (!$end) throw new Error('The promise waits for something that never happens.')
                if ('error' in $end) throw $end.error
                $end.value
                """);
        }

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

    /// <summary>
    /// An engine where <c>fields</c> is what the method Run in the class Test makes of a <c>form</c>, as in client/form.js, with the rules
    /// of its fields in <c>$rules</c>. All elements are on the page.
    /// </summary>
    /// <param name="code">The C#.</param>
    /// <param name="start">What the form begins with, as JavaScript.</param>
    /// <param name="rules">The rules, as JSON.</param>
    /// <param name="culture">The culture of the page.</param>
    public static JsEngine CreateForm(string code, string start, string rules, CultureInfo culture)
    {
        var compilation = Compile(code);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var (name, script) = Translate(compilation, "Run", out var errors);
        Assert.Empty(errors);
        return CreateEngine($$"""
            globalThis.addEventListener = () => {}
            globalThis.document = { getElementById: () => ({ validationMessage: '' }) }
            {{ClientFiles.Read("form", typeof(View).Assembly, []).Replace("export function create", "function create")}}
            const $rules = {{rules}}
            {{script}}
            globalThis.form = create('g0', {{start}}, 'failure', { signal: value => ({ value }), batch: run => run() })
            globalThis.fields = {{name}}(form)
            """, culture);
    }

    /// <summary>An engine that has run a script, with what the script uses of client/dotnet.js.</summary>
    public static JsEngine CreateEngine(string script, CultureInfo culture)
    {
        var engine = CreateEngine();
        AddLibraries(engine, script, culture);
        engine.Execute(script);
        return engine;
    }

    private static JsEngine CreateEngine()
    {
        var engine = new JsEngine();
        // The engine has no timers. Nothing here depends on how long they take.
        engine.Execute("globalThis.setTimeout = run => void Promise.resolve().then(run); globalThis.clearTimeout = () => {}");
        return engine;
    }

    /// <summary>
    /// Adds client/dotnet.js as <c>net</c>, set to a culture, and client/http.js as <c>$http</c>. As in an app, they only have what the
    /// script uses.
    /// </summary>
    private static void AddLibraries(JsEngine engine, string script, CultureInfo culture)
    {
        using var output = new MemoryStream();
        using (var json = new Utf8JsonWriter(output))
        {
            CultureJson.Write(json, culture);
        }

        var start = $"net.setCulture({Encoding.UTF8.GetString(output.ToArray())})";
        var http = Read("http", ScriptParts.UsedOf("$http", [script]));
        Add("net", Read("dotnet", ScriptParts.UsedOf("net", [start, script, http])));
        engine.Execute(start);
        Add("$http", http);

        static string Read(string module, IEnumerable<string> used) => ClientFiles.Read(module, typeof(View).Assembly, used);

        void Add(string name, string library)
        {
            const string Export = @"\bexport (?=(?:let|class|(?:async )?function\*?) ?([\w$]+))";
            var names = Regex.Matches(library, Export).Select(m => m.Groups[1].Value);
            engine.Execute(s_libraries.GetOrAdd(
                $"globalThis.{name} = (() => {{ {Regex.Replace(library, Export, "").Replace("import.meta.url", "''")}\nreturn {{ {string.Join(", ", names)} }} }})()",
                code => Script.Load(Script.Compile(code))));
        }
    }

    /// <summary>Adds as much as client/http.js needs of what browsers have.</summary>
    private static void AddFetch(JsEngine engine, HttpClient http)
    {
        engine.SetFunction("request", 4, a =>
        {
            using var request = new HttpRequestMessage(new(a.Text(0)), a.Text(1))
            {
                Content = a[2] is null or Null ? null
                    : new StringContent(a.Text(2), System.Net.Http.Headers.MediaTypeHeaderValue.Parse(a.Text(3))),
            };
            using var response = http.Send(request);
            return JsonSerializer.Serialize<object[]>(
                [(int)response.StatusCode, response.ReasonPhrase ?? "", new StreamReader(response.Content.ReadAsStream()).ReadToEnd()]);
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
              const [status, statusText, text] = JSON.parse(request(method, url, body ?? null, headers['Content-Type'] ?? null))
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
