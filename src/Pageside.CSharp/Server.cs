using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pageside.CSharp;

/// <summary>
/// Renders views to HTML. client/csjsx.js takes over the HTML in the browser, and describes how it is marked. The two must
/// go through a page in the same order and agree on every node.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class Server
{
    // Keeps clicks and forms until client/csjsx.js is ready for them. A form would otherwise be sent by the browser itself, which is
    // right for one that says where to.
    internal const string EarlyEvents =
        "csjsxEvents=[];addEventListener('click',csjsxEvents.add=e=>{if(e.type=='submit'){if(e.target.hasAttribute('action'))return;e.preventDefault()}"
        + "csjsxEvents.push(e)},true);addEventListener('submit',csjsxEvents.add,true)";

    // A page renders on one thread from start to end.
    [ThreadStatic]
    private static HtmlOutput? _current;

    /// <summary>Whether what is rendered now is only on the server, so that a component for the browser becomes an island.</summary>
    public static bool IsStatic => _current is { IsStatic: true };

    /// <summary>What a component marked <see cref="ClientAttribute"/> returns when <see cref="IsStatic"/>.</summary>
    /// <param name="name">What the island is called.</param>
    /// <param name="render">Calls the component again.</param>
    /// <param name="arguments">What the component was given.</param>
    public static View Island(string name, Func<View> render, params object?[] arguments) => new ClientPart(name, render, arguments);

    /// <summary>Renders a page that the browser takes over to a whole document.</summary>
    internal static string ClientDocument(string language, Func<View> page)
    {
        var body = Render(page, isStatic: false);
        return Document(language, body, $"<div id=\"root\">{body}</div>");
    }

    /// <summary>Renders a page that only the server has to a whole document, and tells which islands are in it.</summary>
    internal static (string Html, IReadOnlyCollection<IDotNetIsland> Islands) Document(string language, Func<View> page, Func<string, CsjsxIsland> find)
    {
        var body = Render(page, isStatic: true);
        if (body.Islands.Count == 0)
        {
            return (Document(language, body, body.ToString()), []);
        }

        var islands = body.Islands.Select(i => i.Name).Distinct().ToDictionary(name => name, find);
        var json = CultureJson.Document(islands.Values.Any(i => i.UsesCulture), json =>
        {
            json.WriteStartArray("islands");
            foreach (var (name, arguments, id) in body.Islands)
            {
                json.WriteStartObject();
                json.WriteString("name", name);
                json.WriteNumber("id", id);
                json.WriteStartArray("values");
                islands[name].Write(json, arguments);
                json.WriteEndArray();
                json.WriteEndObject();
            }

            json.WriteEndArray();
            if (islands.Values.Any(i => i.Fields.Count > 0))
            {
                json.WriteStartObject("rules");
                foreach (var island in islands.Values.Where(i => i.Fields.Count > 0))
                {
                    json.WritePropertyName(island.Name);
                    FieldRules.Write(json, island.Fields);
                }

                json.WriteEndObject();
            }
        });
        return (Document(language, body, $"{body}<script id=\"pageside-islands\" type=\"application/json\">{json}</script>"), islands.Values);
    }

    private static string Document(string language, HtmlOutput output, string body) =>
        $"<html lang=\"{HtmlOutput.Escape(language)}\"><head>{output.Title}{output.Head}</head><body>{body}</body></html>";

    private static HtmlOutput Render(Func<View> page, bool isStatic)
    {
        var previous = _current;
        var body = _current = new(isStatic);
        try
        {
            body.Hole(page, marks: false);
            return body;
        }
        finally
        {
            _current = previous;
        }
    }

    internal static string NextId() =>
        _current is { } output
            ? string.Create(CultureInfo.InvariantCulture, $"g{output.Ids++}")
            : throw new InvalidOperationException("UniqueId can only be used while a page is rendered.");

    internal sealed class Markup(Template template, Func<object?>[] holes) : View
    {
        public bool IsElement => template.IsElement;
        public void Write(HtmlOutput output) => template.Write(output, holes);
    }

    internal sealed class Component(Func<View> render) : View
    {
        public View? Render() => render();
    }

    internal sealed class ClientPart(string name, Func<View> render, object?[] arguments) : View
    {
        public string Name => name;
        public object?[] Arguments => arguments;
        public View Render() => render();
    }

    internal sealed class Title(View? children) : View
    {
        public View? Children => children;
    }

    internal sealed class Head(View? children) : View
    {
        public View? Children => children;
    }

    internal abstract class List : View
    {
        public abstract IEnumerable<View?> Rows();
    }

    internal sealed class List<T>(Func<IEnumerable<T>> items, Func<T, View> render) : List
    {
        public override IEnumerable<View?> Rows() => items().Select(render);
    }
}

/// <summary>A piece of markup, without what is in its holes.</summary>
/// <param name="isElement">Whether it is one element, and not several nodes.</param>
/// <param name="write">Writes it as HTML.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class Template(bool isElement, Action<HtmlOutput, Func<object?>[]> write)
{
    internal bool IsElement => isElement;
    internal void Write(HtmlOutput output, Func<object?>[] holes) => write(output, holes);
}

/// <summary>Writes the HTML of a page. The generated code calls it.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed partial class HtmlOutput
{
    private static readonly HashSet<string> s_addresses =
        new(["href", "xlink:href", "src", "action", "formaction", "data"], StringComparer.OrdinalIgnoreCase);

    private readonly StringBuilder _html = new();
    private bool _isStatic;
    private bool _inHead;

    /// <summary>The element around what is written, if it changes the rules: svg, math or foreignobject.</summary>
    private string _outer = "";

    internal HtmlOutput(bool isStatic) => _isStatic = isStatic;

    /// <summary>Whether the browser gets what is written now as it is, and nothing more.</summary>
    internal bool IsStatic => _isStatic && !_inHead;

    /// <summary>The islands so far: what they are called, what they were given, and the number that their first id has.</summary>
    internal List<(string Name, object?[] Arguments, int Id)> Islands { get; } = [];

    internal int Ids { get; set; }

    /// <summary>The title element. The last title on the page is the one that counts.</summary>
    internal string? Title { get; private set; }

    /// <summary>The other elements for the head of the document.</summary>
    internal string? Head { get; private set; }

    /// <inheritdoc />
    public override string ToString() => _html.ToString();

    /// <summary>Writes HTML as it is.</summary>
    public void Html(string html) => _html.Append(html);

    /// <summary>Writes what is in an element.</summary>
    /// <param name="hole">Gives the content.</param>
    /// <param name="marks">Whether the browser needs to see where the content starts and ends.</param>
    public void Hole(Func<object?> hole, bool marks)
    {
        Start(marks);
        Content(Resolve(hole()));
        End(marks);
    }

    /// <summary>Writes an attribute, or nothing when the value is null.</summary>
    public void Attribute(string name, object? value)
    {
        if (value is not null)
        {
            var text = value is bool flag ? flag ? "true" : "false" : ToText(value);
            Html($" {name}=\"{(IsCode(name, text) ? "unsafe:" : "")}{Escape(text)}\"");
        }
    }

    /// <summary>Writes an attribute that is either there or not.</summary>
    public void Flag(string name, object? value)
    {
        if (value is not (null or false or ""))
        {
            Html($" {name}");
        }
    }

    /// <summary>Writes the attributes that a library has made.</summary>
    /// <param name="attributes">The attributes.</param>
    /// <param name="own">Names in lower case that are left out, since the element has them itself.</param>
    public void Spread(object? attributes, params ReadOnlySpan<string> own)
    {
        foreach (var (name, value) in (Attributes?)attributes ?? [])
        {
            if (own.Contains(name.ToLowerInvariant()))
            {
                continue;
            }

            if (value is bool)
            {
                Flag(name, value);
            }
            else
            {
                Attribute(name, value);
            }
        }
    }

    /// <summary>Writes the value among the attributes that a library has made, for an element that has it as its content.</summary>
    public void SpreadValue(object? attributes) =>
        Content(((Attributes?)attributes)?.LastOrDefault(a => a.Key == "value").Value);

    /// <summary>Writes a class attribute with the names that apply.</summary>
    public void Classes(params object?[] names) =>
        Attribute("class", string.Join(' ', names.Where(n => n is not (null or "")).Select(n => ToText(n!))));

    /// <summary>Writes a value as HTML.</summary>
    public void Raw(object? value) => Html(value is null or bool ? "" : ToText(value));

    /// <summary>
    /// Writes a value as the content of a script or style element. HTML has no way to write a text there that has the end of the
    /// element in it. So one letter of it is written in the way of JavaScript, which JSON has too, or of CSS.
    /// </summary>
    public void RawText(string element, object? value)
    {
        var text = value is null or bool ? "" : ToText(value);
        Html(_outer is "svg" or "math" ? Escape(text)
            : element == "script" ? ScriptTag().Replace(text, s => $"\\u{(int)s.ValueSpan[0]:x4}")
            : StyleEnd().Replace(text, s => $"\\{(int)s.ValueSpan[0]:x} "));
    }

    /// <summary>
    /// Tells that what comes now is in an image or a formula. There, a script or style element has the same rules for its
    /// content as any other. An image can have HTML in foreignObject, but in a formula that is a name like any other.
    /// </summary>
    /// <param name="element">svg, math or foreignobject.</param>
    /// <returns>What <see cref="Leave"/> needs after it.</returns>
    public string Enter(string element)
    {
        var before = _outer;
        // Nothing in a formula leads out of it here. Too much is written as text then, and never too little.
        _outer = before == "math" ? before : element;
        return before;
    }

    /// <summary>Tells that the image or the formula has ended.</summary>
    public void Leave(string outer) => _outer = outer;

    internal static string Escape(string text) =>
        text.AsSpan().IndexOfAny("&<\"") < 0 ? text : text.Replace("&", "&amp;").Replace("<", "&lt;").Replace("\"", "&quot;");

    // The start of a script matters too, since after <!-- it makes the browser skip the next end.
    [GeneratedRegex("(?<=</?)s(?=cript)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScriptTag();

    [GeneratedRegex("(?<=</)s(?=tyle)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StyleEnd();

    /// <summary>
    /// Whether an attribute has an address that runs as JavaScript. It then gets something before it, so that it leads nowhere.
    /// client/csjsx.js does the same.
    /// </summary>
    private static bool IsCode(string name, string text) =>
        text.Contains(':') && s_addresses.Contains(name) && JavaScriptAddress().IsMatch(text);

    // Browsers skip these characters at the start, and line breaks and tabs anywhere.
    [GeneratedRegex(
        @"^[\0- ]*j[\t\n\r]*a[\t\n\r]*v[\t\n\r]*a[\t\n\r]*s[\t\n\r]*c[\t\n\r]*r[\t\n\r]*i[\t\n\r]*p[\t\n\r]*t[\t\n\r]*:",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JavaScriptAddress();

    private void Content(object? value)
    {
        switch (value)
        {
            case null or bool:
                break;
            case Server.Markup markup:
                markup.Write(this);
                break;
            case Server.List list:
                foreach (var row in list.Rows())
                {
                    Row(Resolve(row));
                }

                break;
            case Server.ClientPart part:
                // The browser finds it by its number.
                Html($"<!--island {Islands.Count}-->");
                Islands.Add((part.Name, part.Arguments, Ids));
                _isStatic = false;
                Content(Resolve(part.Render()));
                _isStatic = true;
                Html("<!--/island-->");
                break;
            case Server.Title title:
                Title = $"<title>{Apart(title.Children)}</title>";
                break;
            case Server.Head head:
                var ids = Ids;
                var elements = Apart(head.Children);
                Head += elements;
                // The browser leaves this out when it takes over, so there it must not use up any ids.
                Ids = _isStatic ? Ids : ids;
                break;
            default:
                Html(Escape(ToText(value)));
                break;
        }
    }

    private void Row(object? row)
    {
        var marks = row is not Server.Markup { IsElement: true };
        Start(marks);
        Content(row);
        End(marks);
    }

    /// <summary>The HTML of something that isn't where the page has it. The browser doesn't take it over.</summary>
    private string Apart(View? content)
    {
        var (start, before) = (_html.Length, _inHead);
        _inHead = true;
        Content(Resolve(content));
        _inHead = before;
        var html = _html.ToString(start, _html.Length - start);
        _html.Length = start;
        return html;
    }

    private void Start(bool marks) => Html(marks && !_inHead && !_isStatic ? "<!--$-->" : "");

    private void End(bool marks) => Html(marks && !_inHead && !_isStatic ? "<!--/-->" : "");

    private static object? Resolve(object? value)
    {
        while (value is Server.Component component)
        {
            value = component.Render();
        }

        return value;
    }

    /// <summary>The same text as the browser makes of the value. The generator has checked that it can.</summary>
    private static string ToText(object value) =>
        value is IFormattable formattable ? formattable.ToString(null, CultureInfo.CurrentCulture) : value.ToString() ?? "";
}
