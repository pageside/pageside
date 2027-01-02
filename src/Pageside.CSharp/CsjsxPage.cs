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

[assembly: Pageside.CSharp.JavaScriptModule("csjsx")]
[assembly: Pageside.CSharp.JavaScriptModule("dotnet")]
[assembly: Pageside.CSharp.JavaScriptModule("http")]
[assembly: Pageside.CSharp.JavaScriptModule("form")]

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
    public virtual string OwnScript => "";

    /// <inheritdoc />
    public virtual IReadOnlyList<PageAsset> Assets(AppScripts app) => Style == "" ? [] : [new(File, "css", Style)];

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

    /// <summary>The properties with rules that the page has fields for. The JavaScript knows them by their place here.</summary>
    protected virtual IReadOnlyList<(Type? Type, string Property)> Fields => [];

    /// <inheritdoc />
    public override (string Html, IReadOnlyCollection<IDotNetIsland> Islands) Render(object model, string language, Func<string, IDotNetIsland> islands) =>
        (Server.ClientDocument(language, () => Page((TModel)model)), []);

    /// <inheritdoc />
    public override string Json(object model) => CultureJson.Document(usesCulture, json =>
    {
        json.WritePropertyName("model");
        Write(json, (TModel)model);
        if (Fields.Count > 0)
        {
            json.WritePropertyName("rules");
            FieldRules.Write(json, Fields);
        }
    });

    /// <inheritdoc />
    public override string OwnScript => Script;

    /// <inheritdoc />
    public override IReadOnlyList<PageAsset> Assets(AppScripts app) =>
        [.. ClientFiles.Of(File, Script, usesDotNet, usesHttp, modules, app), .. base.Assets(app)];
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

    /// <summary>The properties with rules that the component has fields for. The JavaScript knows them by their place here.</summary>
    protected internal virtual IReadOnlyList<(Type? Type, string Property)> Fields => [];

    /// <inheritdoc />
    public string OwnScript => Script;

    /// <inheritdoc />
    public IReadOnlyList<PageAsset> Assets(AppScripts app) => ClientFiles.Of(name, Script, usesDotNet, usesHttp, modules, app);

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
    private static readonly Assembly s_own = typeof(ClientFiles).Assembly;

    /// <summary>The script itself, and after it those that it imports.</summary>
    public static IReadOnlyList<PageAsset> Of(
        string name, string script, bool usesDotNet, bool usesHttp, (string Name, Assembly Assembly)[] modules, AppScripts app)
    {
        List<(string Name, PageAsset Asset)> shared = [("$", Module("csjsx", s_own))];
        if (usesDotNet || usesHttp)
        {
            shared.Add(("net", DotNet()));
        }

        if (usesHttp)
        {
            shared.Add(("$http", app.Share("http", () => new("http", "js", $"import * as net from './{DotNet().File}'\n{Http()}"))));
        }

        shared.AddRange(modules.Select(m => (m.Name, Module(m.Name, m.Assembly))));
        var imports = string.Concat(shared.Select(s => $"import * as {s.Name} from './{s.Asset.File}'\n"));
        return [new(name, "js", imports + script), .. shared.Select(s => s.Asset)];

        PageAsset Module(string module, Assembly assembly) =>
            app.Share((module, assembly), () => new(module, "js", Read(module, assembly, ScriptParts.UsedOf(module, app.Own))));

        PageAsset DotNet() => app.Share("net", () => new("dotnet", "js", Read("dotnet", s_own, ScriptParts.UsedOf("net", [.. app.Own, Http()]))));

        string Http() => Read("http", s_own, ScriptParts.UsedOf("$http", app.Own));
    }

    /// <summary>Returns the JavaScript of a module.</summary>
    /// <param name="module">What the module is called.</param>
    /// <param name="assembly">Has it as a resource.</param>
    /// <param name="used">What the app uses of it. If it isn't divided, everything is returned.</param>
    public static string Read(string module, Assembly assembly, IEnumerable<string> used)
    {
        if (assembly.GetManifestResourceStream($"{module}.parts") is { } parts)
        {
            return new ScriptParts(Text(parts)).Only(used);
        }

        var script = Text(assembly.GetManifestResourceStream($"{module}.js")
            ?? throw new FileNotFoundException($"{assembly.GetName().Name} has no embedded resource with the name '{module}.js'."));
        var isCompact = assembly.GetCustomAttributes<JavaScriptModuleAttribute>().First(m => m.Name == module).IsCompact;
        return isCompact ? Comments().Replace(script, "") : script;

        static string Text(Stream stream)
        {
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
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
