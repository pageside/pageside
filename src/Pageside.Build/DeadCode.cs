using System.Text.RegularExpressions;
using Pageside.Compiler;

namespace Pageside.Build;

/// <summary>Finds what does nothing in a file that only the server runs, since it needs the browser.</summary>
internal static partial class DeadCode
{
    /// <param name="source">What is in the file. The compiler has read it already, so nothing is wrong in it.</param>
    /// <param name="file">The name of the file.</param>
    public static IReadOnlyList<Place> Find(string source, string file)
    {
        var contents = Contents.Of(source, file);
        return [.. contents.Uses.Where(u => OnlyInBrowser(u.Module, u.Name)).Select(u => new Place(u.Name, u.Line, u.Column))
            .Concat(contents.Handlers).Concat(contents.Callbacks.Where(c => Event().IsMatch(c.Name)))
            .OrderBy(p => p.Line).ThenBy(p => p.Column)];
    }

    private static bool OnlyInBrowser(string module, string name) => module switch
    {
        "react" or "preact/hooks" or "preact/compat" => name is "useState" or "useReducer" or "useEffect" or "useLayoutEffect" or "useInsertionEffect"
            or "useEffectEvent" or "useImperativeHandle" or "useTransition" or "useOptimistic" or "useActionState",
        "@preact/signals" => name is "useSignal" or "useSignalEffect",
        _ => module.StartsWith("@pageside/headless/", StringComparison.Ordinal),
    };

    /// <summary>
    /// The events that HTML has. A component can have others that it calls while it is rendered, such as <c>onRow</c> for how a row looks.
    /// </summary>
    [GeneratedRegex("""
        ^on(Click|DoubleClick|AuxClick|ContextMenu|Mouse(Down|Up|Enter|Leave|Move|Over|Out)|Pointer(Down|Up|Enter|Leave|Move|Over|Out|Cancel)
        |(Got|Lost)PointerCapture|Touch(Start|End|Move|Cancel)|Key(Down|Up|Press)|(Before)?Input|Change|Invalid|Reset|Submit|Select|Focus|Blur
        |Copy|Cut|Paste|Drag(Start|End|Enter|Leave|Over|Exit)?|Drop|Scroll(End)?|Wheel|Load|Error|(Before)?Toggle|Close|Cancel
        |Animation(Start|End|Iteration)|Transition(Start|End|Run|Cancel)|Composition(Start|End|Update)|Play|Pause|Ended|TimeUpdate)(Capture)?$
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Event();
}
