using System.Buffers;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;

[assembly: Pageside.CSharp.JavaScriptModule("csjsx", IsCompact = true)]
[assembly: Pageside.CSharp.JavaScriptModule("dotnet", IsCompact = true)]
[assembly: Pageside.CSharp.JavaScriptModule("http", IsCompact = true)]
[assembly: Pageside.CSharp.JavaScriptModule("form", IsCompact = true)]

namespace Pageside.CSharp;

/// <summary>A page in C#. Generated code inherits it, or <see cref="CsjsxClientPage{TModel}"/>.</summary>
/// <param name="name">The page's name, as in <see cref="PageAttribute"/>.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class CsjsxPage<TModel>(string name) : IDotNetPage
{
    private protected string File { get; } = name.Replace('/', '.');

    /// <summary>The CSS, or an empty string.</summary>
    protected abstract string Style { get; }

    /// <summary>Makes the page.</summary>
    protected abstract View Page(TModel model);

    /// <inheritdoc />
    public virtual (string Html, IReadOnlyCollection<IDotNetIsland> Islands) Render(object model, string language, Func<string, IDotNetIsland> islands) =>
        Server.Document(language, () => Page((TModel)model), name => (CsjsxIsland)islands(name));

    /// <inheritdoc />
    public virtual string? Json(object model) => null;

    /// <inheritdoc />
    public virtual IReadOnlyList<PageAsset> Assets() => Style == "" ? [] : [new(File, "css", Style)];

    /// <inheritdoc />
    public virtual IReadOnlyList<ServerCall> Calls() => [];

    /// <inheritdoc />
    public string EarlyScript => Server.EarlyEvents;

    /// <summary>
    /// What a page has instead of something that it only can use in the browser. It isn't null, since a method in it can be what
    /// an event calls.
    /// </summary>
    protected static T InBrowser<T>() where T : class => Unused<T>.Value;
}

/// <summary>A page in C# that the browser takes over, with the JavaScript that it has been translated to. Generated code inherits it.</summary>
/// <param name="name">The page's name, as in <see cref="PageAttribute"/>.</param>
/// <param name="usesDotNet">Whether the JavaScript uses what is in client/dotnet.js.</param>
/// <param name="usesCulture">Whether the JavaScript writes or reads numbers and dates.</param>
/// <param name="usesHttp">Whether the JavaScript uses what is in client/http.js.</param>
/// <param name="modules">The JavaScript files from libraries that it uses, as in <see cref="JavaScriptModuleAttribute"/>.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class CsjsxClientPage<TModel>(
    string name, bool usesDotNet, bool usesCulture, bool usesHttp, params (string Name, Assembly Assembly)[] modules) : CsjsxPage<TModel>(name)
{
    /// <summary>The JavaScript, without its imports.</summary>
    protected abstract string Script { get; }

    /// <summary>Writes what the page uses of the view model.</summary>
    protected abstract void Write(Utf8JsonWriter json, TModel model);

    /// <inheritdoc />
    public override (string Html, IReadOnlyCollection<IDotNetIsland> Islands) Render(object model, string language, Func<string, IDotNetIsland> islands) =>
        (Server.ClientDocument(language, () => Page((TModel)model)), []);

    /// <inheritdoc />
    public override string Json(object model) => CultureJson.Document(usesCulture, json =>
    {
        json.WritePropertyName("model");
        Write(json, (TModel)model);
    });

    /// <inheritdoc />
    public override IReadOnlyList<PageAsset> Assets() =>
        [.. ClientFiles.Of(File, Script, usesDotNet, usesHttp, modules), .. base.Assets()];
}

/// <summary>
/// A component marked <see cref="ClientAttribute"/>, with the JavaScript that it has been translated to. Generated code inherits it.
/// </summary>
/// <param name="name">What it is called in the page.</param>
/// <param name="usesDotNet">Whether the JavaScript uses what is in client/dotnet.js.</param>
/// <param name="usesCulture">Whether the JavaScript writes or reads numbers and dates.</param>
/// <param name="usesHttp">Whether the JavaScript uses what is in client/http.js.</param>
/// <param name="modules">The JavaScript files from libraries that it uses, as in <see cref="JavaScriptModuleAttribute"/>.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class CsjsxIsland(
    string name, bool usesDotNet, bool usesCulture, bool usesHttp, params (string Name, Assembly Assembly)[] modules) : IDotNetIsland
{
    /// <inheritdoc />
    public string Name => name;

    internal bool UsesCulture => usesCulture;

    /// <summary>The JavaScript, without its imports.</summary>
    protected abstract string Script { get; }

    /// <summary>Writes what the component uses of its arguments.</summary>
    public abstract void Write(Utf8JsonWriter json, object?[] arguments);

    /// <inheritdoc />
    public IReadOnlyList<PageAsset> Assets() => ClientFiles.Of(name, Script, usesDotNet, usesHttp, modules);

    /// <inheritdoc />
    public virtual IReadOnlyList<ServerCall> Calls() => [];

    /// <summary>What stands for an object that isn't used, when there has to be one.</summary>
    protected static T InBrowser<T>() where T : class => Unused<T>.Value;
}

internal static class Unused<T>
{
    public static T Value { get; } = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
}

/// <summary>The scripts of a page or an island. Most of them are shared.</summary>
internal static partial class ClientFiles
{
    private static readonly PageAsset s_csjsx = Read("csjsx", typeof(ClientFiles).Assembly);

    private static readonly PageAsset s_dotNet = Read("dotnet", typeof(ClientFiles).Assembly);

    private static readonly PageAsset s_http = Read("http", typeof(ClientFiles).Assembly, $"import * as net from './{s_dotNet.File}'\n");

    /// <summary>The script itself, and after it those that it imports.</summary>
    public static IReadOnlyList<PageAsset> Of(string name, string script, bool usesDotNet, bool usesHttp, (string Name, Assembly Assembly)[] modules)
    {
        List<(string Name, PageAsset Asset)> shared = [("$", s_csjsx)];
        if (usesDotNet || usesHttp)
        {
            shared.Add(("net", s_dotNet));
        }

        if (usesHttp)
        {
            shared.Add(("$http", s_http));
        }

        shared.AddRange(modules.Select(m => (m.Name, Read(m.Name, m.Assembly))));
        var imports = string.Concat(shared.Select(s => $"import * as {s.Name} from './{s.Asset.File}'\n"));
        return [new(name, "js", imports + script), .. shared.Select(s => s.Asset)];
    }

    private static PageAsset Read(string name, Assembly assembly, string imports = "")
    {
        using var stream = assembly.GetManifestResourceStream($"{name}.js")
            ?? throw new FileNotFoundException($"{assembly.GetName().Name} has no embedded resource with the name '{name}.js'.");
        var script = new StreamReader(stream).ReadToEnd();
        var isCompact = assembly.GetCustomAttributes<JavaScriptModuleAttribute>().First(m => m.Name == name).IsCompact;
        return new(name, "js", imports + (isCompact ? Comments().Replace(script, "") : script));
    }

    [GeneratedRegex(@"^\s*(//.*|/\*\*((?!\*/)[\s\S])*\*/)?\s*\n|^[ ]+", RegexOptions.Multiline)]
    private static partial Regex Comments();
}

/// <summary>Tells the browser how the server's culture writes numbers and dates, so that both write the same.</summary>
internal static class CultureJson
{
    private static readonly JsonWriterOptions s_options = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    /// <summary>JSON for a page, safe to place inside HTML.</summary>
    /// <param name="usesCulture">Whether the page writes or reads numbers and dates.</param>
    /// <param name="write">Writes the rest of the object.</param>
    public static string Document(bool usesCulture, Action<Utf8JsonWriter> write)
    {
        var output = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(output, s_options))
        {
            json.WriteStartObject();
            write(json);
            if (usesCulture)
            {
                json.WritePropertyName("culture");
                Write(json, CultureInfo.CurrentCulture);
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(output.WrittenSpan);
    }

    public static void Write(Utf8JsonWriter json, CultureInfo culture)
    {
        var numbers = culture.NumberFormat;
        json.WriteStartObject();
        json.WriteString("name", culture.Name);
        json.WriteString("minus", numbers.NegativeSign);
        json.WriteString("point", numbers.NumberDecimalSeparator);
        json.WriteString("infinity", numbers.PositiveInfinitySymbol);
        json.WriteString("nan", numbers.NaNSymbol);
        WriteStyle("n", "N0", numbers.NumberDecimalDigits, numbers.NumberDecimalSeparator, numbers.NumberGroupSeparator, numbers.NumberGroupSizes);
        WriteStyle("p", "P0", numbers.PercentDecimalDigits, numbers.PercentDecimalSeparator, numbers.PercentGroupSeparator, numbers.PercentGroupSizes);
        WriteStyle("c", "C0", numbers.CurrencyDecimalDigits, numbers.CurrencyDecimalSeparator, numbers.CurrencyGroupSeparator, numbers.CurrencyGroupSizes);

        var dates = culture.DateTimeFormat;
        json.WriteStartObject("dates");
        if (dates.Calendar is not GregorianCalendar)
        {
            throw new NotSupportedException($"Pages in C# can't use the calendar of the culture '{culture.Name}'.");
        }

        WriteNames("months", dates.MonthNames);
        if (!dates.MonthNames.SequenceEqual(dates.MonthGenitiveNames))
        {
            WriteNames("genitive", dates.MonthGenitiveNames);
        }

        WriteNames("shortMonths", dates.AbbreviatedMonthNames);
        if (!dates.AbbreviatedMonthNames.SequenceEqual(dates.AbbreviatedMonthGenitiveNames))
        {
            WriteNames("shortGenitive", dates.AbbreviatedMonthGenitiveNames);
        }

        WriteNames("days", dates.DayNames);
        WriteNames("shortDays", dates.AbbreviatedDayNames);
        json.WriteString("am", dates.AMDesignator);
        json.WriteString("pm", dates.PMDesignator);
        json.WriteString("date", dates.DateSeparator);
        json.WriteString("time", dates.TimeSeparator);
        json.WriteString("d", dates.ShortDatePattern);
        json.WriteString("D", dates.LongDatePattern);
        json.WriteString("t", dates.ShortTimePattern);
        json.WriteString("T", dates.LongTimePattern);
        json.WriteString("M", dates.MonthDayPattern);
        json.WriteString("Y", dates.YearMonthPattern);
        json.WriteEndObject();
        json.WriteEndObject();

        void WriteStyle(string name, string format, int digits, string point, string group, int[] sizes)
        {
            // Writing a one and looking at what is around it saves the tables of patterns.
            var one = format == "P0" ? 0.01m : 1m;
            json.WriteStartObject(name);
            json.WriteNumber("digits", digits);
            json.WriteString("positive", one.ToString(format, culture).Replace('1', 'n'));
            json.WriteString("negative", (-one).ToString(format, culture).Replace('1', 'n'));
            json.WriteString("point", point);
            json.WriteString("group", group);
            json.WriteStartArray("sizes");
            foreach (var size in sizes)
            {
                json.WriteNumberValue(size);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        void WriteNames(string name, string[] names)
        {
            json.WriteStartArray(name);
            foreach (var text in names)
            {
                json.WriteStringValue(text);
            }

            json.WriteEndArray();
        }
    }
}
