using System.Text.RegularExpressions;
using Pageside.Compiler;

namespace Pageside.Build;

/// <summary>Finds what does nothing in a file that only the server runs, since it needs the browser.</summary>
internal static partial class DeadCode
{
    /// <summary>The compiler can read code with thousands of expressions inside each other, which needs more than an ordinary stack.</summary>
    private const int StackSize = 256 * 1024 * 1024;

    /// <param name="source">What is in the file. The compiler has read it already, so nothing is wrong in it.</param>
    /// <param name="file">The name of the file.</param>
    public static IReadOnlyList<Place> Find(string source, string file)
    {
        IReadOnlyList<Place> found = [];
        var thread = new Thread(() => found = FindNow(source, file), StackSize);
        thread.Start();
        thread.Join();
        return found;
    }

    private static List<Place> FindNow(string source, string file)
    {
        var contents = Contents.Of(source, file);
        return [.. contents.Uses.Where(u => OnlyInBrowser(u.Module, u.Name)).Select(u => new Place(u.Name, u.Line, u.Column))
            .Concat(contents.Handlers).Concat(Functions(Parser.Parse(source, Language.Of(file))))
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
    /// Functions for an event that are given to a component, and those that a form is sent to. <see cref="Contents.Handlers"/> has the
    /// other events. Here it has to be seen that the value is a function: a component can pass on what it was given itself, which is
    /// nothing when only the server uses it, and the action of a form can be an address.
    /// </summary>
    private static IEnumerable<Place> Functions(Tree tree)
    {
        var functions = new HashSet<Symbol>();
        var scopes = tree.References.ToDictionary(r => r.Ident, r => r.Scope);
        Visit(tree.Program);
        var imports = tree.Program.Items!.Where(s => s is { Kind: K.Import, Items: not null }).SelectMany(s => s.Items!)
            .Where(i => !i.Is(F.TypeOnly)).Select(i => tree.Scope.Find(i.A!.Text!)).OfType<Symbol>().ToHashSet();
        foreach (var element in tree.Jsx)
        {
            var isComponent = element.A is not (null or { Kind: K.JsxName });
            foreach (var attribute in element.B!.Items!.Where(a => a is { Kind: K.JsxAttribute, A: not null }))
            {
                // What is imported never is something that the component was given.
                if (isComponent ? Event().IsMatch(attribute.Text!) && (IsFunction(attribute.A!) || SymbolOf(attribute.A!) is { } symbol && imports.Contains(symbol))
                    : attribute.Text is "action" or "formAction" && IsFunction(attribute.A!))
                {
                    var (line, column) = BuildErrors.PlaceIn(tree.Source, attribute.Start);
                    yield return new(attribute.Text!, line, column);
                }
            }
        }

        void Visit(Node? node)
        {
            if (node is null)
            {
                return;
            }

            if (node switch
                {
                    { Kind: K.Function, A: { } name } when node.Is(F.Declaration) => name,
                    { Kind: K.Declarator, A: { Kind: K.Ident } name, B: { } value } when Inside(value).Kind == K.Function => name,
                    _ => null,
                } is { } declared && SymbolOf(declared) is { } symbol)
            {
                functions.Add(symbol);
            }

            Visit(node.A);
            Visit(node.B);
            Visit(node.C);
            Visit(node.D);
            node.Items?.ForEach(Visit);
        }

        bool IsFunction(Node value) => Inside(value).Kind == K.Function || SymbolOf(value) is { } symbol && functions.Contains(symbol);

        Symbol? SymbolOf(Node value) => Inside(value) is { Kind: K.Ident } name ? scopes.GetValueOrDefault(name)?.Find(name.Text!) : null;
    }

    private static Node Inside(Node value)
    {
        while (value is { Kind: K.Paren or K.As, A: { } inner })
        {
            value = inner;
        }

        return value;
    }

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
