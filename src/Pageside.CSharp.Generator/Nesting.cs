using System.Collections.Generic;
using System.Linq;

namespace Pageside.CSharp.Generator;

/// <summary>
/// The rules in HTML for which elements can be in each other. A browser doesn't refuse what is wrong. It ends the element around it, or
/// moves it, and then nothing is where the page expects it. The rules are from
/// https://html.spec.whatwg.org/multipage/parsing.html#parsing-main-inbody and the parts after it.
/// </summary>
internal static class Nesting
{
    /// <summary>What is around something when that isn't known, such as what a component does with its content.</summary>
    public const string Unknown = "";

    /// <summary>These end a paragraph that they are in.</summary>
    private static readonly HashSet<string> s_endsParagraph =
    [
        "address", "article", "aside", "blockquote", "center", "dd", "details", "dialog", "dir", "div", "dl", "dt", "fieldset", "figcaption",
        "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hgroup", "hr", "li", "listing", "main", "menu", "nav", "ol",
        "p", "plaintext", "pre", "search", "section", "summary", "table", "ul", "xmp",
    ];

    /// <summary>In these, an element has nothing to do with what is further out.</summary>
    private static readonly HashSet<string> s_ownScope = ["applet", "caption", "marquee", "object", "table", "td", "template", "th"];

    /// <summary>In these, a list item has nothing to do with what is further out.</summary>
    private static readonly HashSet<string> s_ownItems =
    [
        "article", "aside", "blockquote", "button", "center", "details", "dir", "dl", "fieldset", "figcaption", "figure", "footer", "form", "h1",
        "h2", "h3", "h4", "h5", "h6", "header", "hgroup", "listing", "main", "menu", "nav", "ol", "pre", "search", "section", "select", "summary",
        "tbody", "tfoot", "thead", "tr", "ul",
    ];

    /// <summary>These end a drawing or a formula that they are in.</summary>
    private static readonly HashSet<string> s_endsDrawing =
    [
        "b", "big", "blockquote", "body", "br", "center", "code", "dd", "div", "dl", "dt", "em", "embed", "h1", "h2", "h3", "h4", "h5", "h6", "head",
        "hr", "i", "img", "li", "listing", "menu", "meta", "nobr", "ol", "p", "pre", "ruby", "s", "small", "span", "strong", "strike", "sub", "sup",
        "table", "tt", "u", "ul", "var",
    ];

    /// <summary>What is wrong with an element where it is, or null.</summary>
    /// <param name="name">The name of the element.</param>
    /// <param name="around">The names of the elements around it, from the closest.</param>
    public static string? Problem(string name, IEnumerable<string> around)
    {
        name = name.ToLowerInvariant();
        // In a foreignObject, everything is as on the rest of the page.
        var known = around.Select(a => a.ToLowerInvariant())
            .TakeWhile(a => a is not (Unknown or "foreignobject" or "desc" or "title" or "annotation-xml" or "mi" or "mo" or "mn" or "ms" or "mtext")).ToList();
        if (known.FirstOrDefault(a => a is "svg" or "math") is { } drawing)
        {
            return s_endsDrawing.Contains(name) ? $"<{name}> can't be in <{drawing}>{(drawing == "svg" ? ", only in a <foreignObject> there" : "")}." : null;
        }

        if (known.Count == 0)
        {
            return null;
        }

        return InTable(name, known[0])
            ?? (s_endsParagraph.Contains(name) && Within(known, a => a == "button").Contains("p")
                ? $"<{name}> can't be in <p>. The browser ends <p> there, so use <div> in place of <p>."
            : name is "a" && Within(known).Contains("a") || name is "button" && Within(known).Contains("button")
                || name is "form" && known.TakeWhile(a => a != "template").Contains("form")
                || name is "li" && Within(known, s_ownItems.Contains).Contains("li")
                ? $"<{name}> can't be in another <{name}>."
            : name is "dd" or "dt" && Within(known, s_ownItems.Contains).FirstOrDefault(a => a is "dd" or "dt") is { } item
                ? $"<{name}> can't be in <{item}>."
            : IsHeading(name) && IsHeading(known[0]) || name is "option" or "optgroup" && known[0] == "option" || name is "optgroup" && known[0] == "optgroup"
                ? $"<{name}> can't be in <{known[0]}>."
            : null);
    }

    /// <summary>What is wrong with text that is directly in an element, or null.</summary>
    public static string? TextProblem(string parent) =>
        parent is "table" or "thead" or "tbody" or "tfoot" or "tr" or "colgroup" ? $"Text can't be directly in <{parent}>. Put it in a <td>." : null;

    /// <summary>The names up to where what is further out doesn't matter.</summary>
    private static IEnumerable<string> Within(IEnumerable<string> around, System.Func<string, bool>? isEnd = null) =>
        around.TakeWhile(a => !s_ownScope.Contains(a) && isEnd?.Invoke(a) != true);

    private static bool IsHeading(string name) => name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";

    /// <summary>The parts of a table have to be in each other in the right way. The browser adds what is missing, and moves the rest out.</summary>
    private static string? InTable(string name, string parent)
    {
        var right = name switch
        {
            "tr" => parent is "tbody" or "thead" or "tfoot" ? null : "<tbody>",
            "td" or "th" => parent is "tr" ? null : "<tr>",
            "tbody" or "thead" or "tfoot" or "caption" or "colgroup" => parent is "table" ? null : "<table>",
            "col" => parent is "colgroup" ? null : "<colgroup>",
            _ => null,
        };
        if (parent == "template")
        {
            return null;
        }

        if (right is not null)
        {
            return $"Put <{name}> in {right}.";
        }

        // A hidden <input> can be there. It is the only one that anyone writes in a table.
        return parent is "table" or "tbody" or "thead" or "tfoot" or "tr" or "colgroup"
            && name is not ("tr" or "td" or "th" or "tbody" or "thead" or "tfoot" or "caption" or "colgroup" or "col" or "style" or "script" or "template" or "input")
            ? $"<{name}> can't be directly in <{parent}>. The browser moves it out of the table."
            : null;
    }
}
