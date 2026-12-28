using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Pageside.CSharp.Tests;

/// <summary>Checks that HttpClient does the same in the browser as in .NET.</summary>
public class HttpTests
{
    private const string Types = """
        public enum Size { Small, Large = 4 }
        [JsonConverter(typeof(JsonStringEnumConverter<Color>))] public enum Color { Red, [JsonStringEnumMemberName("dark-blue")] Blue }
        public record Line(string Name, decimal Price, int Count = 1) { [JsonIgnore] public decimal Sum => Price * Count; }
        public record Order(int Id, string? Note, IReadOnlyList<Line> Lines, DateOnly Placed)
        {
            public decimal Total => Lines.Sum(l => l.Sum);
            [JsonPropertyName("vip")] public bool IsVip { get; init; }
            public Dictionary<string, int> Extra { get; init; } = new();
        }
        public class Everything
        {
            public byte Small { get; set; } = 200; public long Long { get; set; } = 9007199254740993; public double Double { get; set; } = 0.1; public float Float { get; set; } = 1.1f;
            public decimal Money { get; set; } = 12.50m; public char Letter { get; set; } = 'å'; public Guid Id { get; set; } = Guid.Empty; public bool Yes { get; set; } = true;
            public DateOnly Date { get; set; } = new(2026, 12, 25); public TimeOnly Clock { get; set; } = new(7, 5, 3); public DateTime When { get; set; } = new DateTime(2026, 12, 25, 7, 5, 3).AddMilliseconds(120); public TimeSpan Length { get; set; } = TimeSpan.FromHours(-30.5);
            public Size Size { get; set; } = Size.Large; public Color Color { get; set; } = Color.Blue; public Size? NoSize { get; set; } public int? Number { get; set; } = 5; public string? Text { get; set; } = "a\"\\\n<åäö>'💡";
            public int[] Numbers { get; set; } = [1, 2]; public HashSet<string> Words { get; set; } = ["x"]; public Dictionary<int, decimal> Prices { get; set; } = new() { [2] = 1.10m }; public string URLPath { get; set; } = "/"; public Everything? Inner { get; set; }
            public string Show() => $"{Small}|{Long}|{Double}|{Float}|{Money}|{Letter}|{Id}|{Yes}|{Date:yyyy-MM-dd}|{Clock:HH:mm:ss}|{When:yyyy-MM-dd HH:mm:ss.fff}|{Length}|{Size}|{Color}|{NoSize == null}|{Number}|{Text}"
                + $"|{string.Join(",", Numbers)}|{string.Join(",", Words)}|{string.Join(",", Prices.Select(p => p.Key + ":" + p.Value))}|{URLPath}|" + (Inner == null ? "-" : Inner.Show());
        }

        """;

    /// <summary>What the server has.</summary>
    private static readonly Dictionary<string, string> s_files = new()
    {
        ["order"] = """{ "id": 7, "note": null, "lines": [{ "name": "Kaffe", "price": 12.50, "count": 2 }, { "NAME": "Te", "price": 1e1 }], "placed": "2026-12-01", "vip": true, "extra": { "a": 1 }, "unknown": { "x": [1.5, "1.5"] } }""",
        ["short"] = """{ "id": 8, "lines": [], "placed": "2026-12-01" }""",
        ["everything"] = """
            { "small": "7", "long": -9223372036854775808, "double": 1.5e-7, "float": 3.3, "money": 0.10, "letter": "x", "id": "0F8FAD5B-D9CB-469F-A165-70867728950E", "yes": false, "date": "2024-02-29", "clock": "23:59:58",
              "when": "2026-01-02T03:04:05.678", "length": "1.02:03:04", "size": 0, "color": "Red", "noSize": 4, "number": null, "text": "1 \"2\" 3.50", "numbers": [], "words": ["b", "b"], "prices": { "-1": 5 }, "urlPath": "x", "inner": { "money": 1.000 } }
            """,
        ["numbers"] = "[1, 2.50, -3e2]",
        ["null"] = "null",
        ["words"] = """{ "a": ["x", null], "b": null }""",
        ["times"] = """["2026-12-25T10:00:00", "2026-12-25", "2026-12-25T10:00:00.1234567", "2026-12-25T10:00:00Z", "2026-06-25T10:00:00+02:00"]""",
        ["offsets"] = """["2026-12-25T10:00:00Z", "2026-06-25T10:00:00.5-03:30"]""",
        ["broken"] = """{ "id": 7, """,
        ["text"] = "Hej på dig",
        ["wrong"] = """{ "id": "x", "lines": [], "placed": "2026-12-01" }""",
        ["fraction"] = """{ "id": 1.5, "lines": [], "placed": "2026-12-01" }""",
        ["large"] = """{ "id": 3000000000, "lines": [], "placed": "2026-12-01" }""",
        ["day"] = """{ "id": 1, "lines": [], "placed": "2026-02-30" }""",
        ["list"] = """{ "id": 1, "lines": {}, "placed": "2026-12-01" }""",
        ["missing-number"] = """{ "id": null, "lines": [], "placed": "2026-12-01" }""",
    };

    private static readonly JsonSerializerOptions s_plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static HttpResponseMessage Answer(HttpRequestMessage request)
    {
        var path = request.RequestUri!.PathAndQuery.TrimStart('/');
        if (path.StartsWith("echo"))
        {
            // .NET writes more letters as \u than it has to.
            var body = request.Content is null ? "nothing" : JsonSerializer.Serialize(JsonDocument.Parse(request.Content.ReadAsStream()), s_plain);
            return new(HttpStatusCode.Created) { Content = new StringContent($"{request.Method} {path} {request.Content?.Headers.ContentType} {body}") };
        }

        return s_files.TryGetValue(path, out var file) ? new(HttpStatusCode.OK) { Content = new StringContent(file, Encoding.UTF8, "application/json") }
            : new(HttpStatusCode.NotFound) { Content = new StringContent("Finns inte") };
    }

    [Fact]
    public void Requests_and_answers_are_the_same_in_the_browser()
    {
        var results = Translation.Run(Types + """
            public static class Test
            {
                private static readonly string[] Bad = ["broken", "text", "wrong", "fraction", "large", "day", "list", "missing-number"];

                public static async Task<string> Reading(HttpClient http)
                {
                    var order = await http.GetFromJsonAsync<Order>("order");
                    var other = (await http.GetFromJsonAsync<Order>("/short"))!;
                    return $"{order!.Id} {order.Note ?? "none"} {order.Total} {order.Lines[1].Name} {order.Lines[1].Count} {order.Placed:yyyy-MM-dd} {order.IsVip} {order.Extra["a"]} {other.Total} {other.IsVip} {other.Extra.Count}";
                }

                public static async Task<string> ReadingEverything(HttpClient http) => (await http.GetFromJsonAsync<Everything>("everything"))!.Show();

                public static async Task<string> ReadingOther(HttpClient http)
                {
                    var numbers = await http.GetFromJsonAsync<List<decimal>>("numbers");
                    var nothing = await http.GetFromJsonAsync<Order>("null");
                    var words = await http.GetFromJsonAsync<Dictionary<string, List<string?>?>>("words");
                    var times = await http.GetFromJsonAsync<DateTime[]>("times");
                    var offsets = await http.GetFromJsonAsync<DateTimeOffset[]>("offsets");
                    return string.Join("|", string.Join(" ", numbers!), $"{nothing == null}{words!["a"]![1] == null}{words["b"] == null}",
                        string.Join(" ", times!.Select(t => t.ToString("yyyy-MM-ddTHH:mm:ss.fff"))), string.Join(" ", offsets!.Select(t => t.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"))), await http.GetStringAsync("text"));
                }

                public static async Task<string> Writing(HttpClient http)
                {
                    var order = new Order(1, null, [new("Åkes \"kaffe\"", 1.50m, 2)], new(2026, 12, 1)) { Extra = { ["Stor"] = 1 } };
                    var answers = new List<HttpResponseMessage>
                    {
                        await http.PostAsJsonAsync("echo", order),
                        await http.PutAsJsonAsync("/echo?a=1", new Everything { Inner = new() { Text = null, Long = long.MinValue, Double = -1.5e300 } }),
                        await http.PatchAsJsonAsync("echo", new[] { (int?)1, null }),
                        await http.PostAsJsonAsync("echo", "text", CancellationToken.None),
                        await http.PostAsJsonAsync("echo", new { Name = "a", When = await http.GetFromJsonAsync<DateTimeOffset[]>("offsets"), Same = await http.GetFromJsonAsync<Everything>("everything") }),
                        await http.DeleteAsync("echo"),
                        await http.GetAsync("echo"),
                    };
                    var text = "";
                    foreach (var answer in answers) { text += $"{(int)answer.StatusCode} {answer.StatusCode} {answer.IsSuccessStatusCode} {await answer.Content.ReadAsStringAsync()}\n"; }
                    return text;
                }

                public static async Task<string> Failing(HttpClient http)
                {
                    using var answer = await http.GetAsync("nowhere");
                    var text = $"{answer.StatusCode} {answer.ReasonPhrase} {answer.IsSuccessStatusCode} {await answer.Content.ReadAsStringAsync()}";
                    try { answer.EnsureSuccessStatusCode(); } catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { text += e.Message; }
                    try { await http.GetStringAsync("nowhere"); } catch (HttpRequestException e) { text += e.StatusCode; }
                    try { await http.GetFromJsonAsync<Order>("nowhere"); } catch (HttpRequestException e) { text += e.Message; }
                    foreach (var file in Bad)
                    {
                        try { await http.GetFromJsonAsync<Order>(file); text += $" {file} was read"; }
                        catch (System.Text.Json.JsonException) { text += " bad"; }
                    }
                    return text;
                }

                public static async Task<string> Canceling(HttpClient http)
                {
                    using (var unused = new CancellationTokenSource()) { unused.Cancel(); }
                    using var source = new CancellationTokenSource();
                    var text = $"{source.IsCancellationRequested} {source.Token.IsCancellationRequested} ";
                    var waiting = Task.Delay(100000, source.Token);
                    source.Cancel();
                    try { source.Token.ThrowIfCancellationRequested(); } catch (OperationCanceledException e) { text += e.Message; }
                    try { await waiting; } catch (TaskCanceledException e) { text += e.Message; }
                    try { await http.GetStringAsync("text", source.Token); } catch (OperationCanceledException) { text += " canceled"; }
                    try { await Task.Delay(TimeSpan.FromMilliseconds(5), source.Token); } catch (InvalidOperationException) { text += "never"; } catch (Exception e) when (e.Message == "") { text += "never"; } catch (OperationCanceledException) { text += " again"; }
                    return text + source.Token.IsCancellationRequested + await http.GetStringAsync("text", default);
                }
            }
            """, CultureInfo.InvariantCulture, Answer);
        Assert.All(results, r => Assert.Equal(r.DotNet, r.JavaScript));
        Assert.All(results, r => Assert.NotEqual("throws", r.DotNet));
        Assert.DoesNotContain("was read", results.Single(r => r.Method == "Failing").DotNet);
    }

    [Fact]
    public void Errors_are_caught_by_their_type()
    {
        var results = Translation.Run("""
            public class OwnException(string message) : ArgumentException(message);
            public static class Test
            {
                private static string Catch(Action run)
                {
                    try { run(); return "nothing"; }
                    catch (OwnException e) { return "own " + e.Message; }
                    catch (ArithmeticException) when (Skip) { return "never"; }
                    catch (ArithmeticException) { return "arithmetic"; }
                    catch (ArgumentException) { return "argument"; }
                    catch (Exception e) when (e.Message.StartsWith("a")) { return "a"; }
                    catch { return "other"; }
                }

                private static readonly bool Skip = false;

                public static string All() => string.Join(",", new Action[]
                {
                    () => { }, () => throw new DivideByZeroException(), () => throw new OverflowException("x"), () => throw new ArgumentException("x"), () => throw new OwnException("x"), () => { _ = "abc".Substring(9); },
                    () => throw new InvalidOperationException("abc"), () => throw new InvalidOperationException("x"), () => { _ = int.Parse("x"); },
                }.Select(Catch));

                public static string Passing()
                {
                    var text = "";
                    try
                    {
                        try { int.Parse("x"); }
                        catch (InvalidOperationException) { text += "never"; }
                        catch (ArgumentException e) { text += e.Message; }
                        finally { text += "finally "; }
                    }
                    catch (FormatException) { text += "format"; }
                    return text;
                }
            }
            """, CultureInfo.InvariantCulture);
        Assert.All(results, r => Assert.Equal(r.DotNet, r.JavaScript));
        Assert.Equal("nothing,arithmetic,arithmetic,argument,own x,argument,a,other,other", results[0].DotNet);
    }
}
