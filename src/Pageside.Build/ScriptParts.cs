using Pageside.Compiler;

namespace Pageside.Build;

/// <summary>
/// Divides the JavaScript that pages in C# share into what it declares, so that an app can leave out what its pages don't use.
/// Pageside.CSharp puts together what an app needs, see ScriptParts.cs there.
/// </summary>
internal static class ScriptParts
{
    /// <summary>
    /// Minifies a module, and returns a line for each declaration in it, in the order that they have. It has the name, the names of the
    /// others that the code uses with a space between, and the code. There is a tab between them.
    /// </summary>
    /// <param name="module">Has nothing but declarations outside of the functions.</param>
    public static string Divide(string module)
    {
        var tree = Parser.Parse(Minifier.Minify(module), new Language(IsTypeScript: false, HasJsx: false));
        var parts = tree.Program.Items!.SelectMany(PartsOf).ToList();
        var uses = parts.ToDictionary(p => p.Name, _ => new SortedSet<string>(StringComparer.Ordinal));
        foreach (var (name, scope, _) in tree.References.Where(r => !r.IsDeclaration))
        {
            if (scope.Find(name.Text!)?.Scope == tree.Scope)
            {
                uses[parts.Last(p => p.Start <= name.Start).Name].Add(name.Text!);
            }
        }

        return string.Join('\n', parts.Select(p => $"{p.Name}\t{string.Join(' ', uses[p.Name])}\t{p.Code}"));

        IEnumerable<(string Name, int Start, string Code)> PartsOf(Node node)
        {
            // Several variables after each other have become one declaration.
            if (node.Kind == K.Var)
            {
                return node.Items!.Select(variable => (NameOf(variable), variable.Start, $"{node.Text} {CodeOf(variable)}"));
            }

            var declaration = node.Kind == K.ExportNamed && node.A is { } exported ? exported : node;
            return [(NameOf(declaration.Kind == K.Var ? declaration.Items!.Single() : declaration), node.Start, CodeOf(node))];
        }

        string NameOf(Node node) => node is { Kind: K.Declarator or K.Function or K.Class, A: { Kind: K.Ident, Text: { } name } }
            ? name : throw new ClientBuildException($"This can't be a part of its own, since it doesn't declare one name: {CodeOf(node)}");

        string CodeOf(Node node)
        {
            var code = tree.Source[node.Start..node.End].TrimEnd(';');
            return !code.Contains('\n') ? code : throw new ClientBuildException($"This can't be a part of its own, since a text in it has several lines: {code}");
        }
    }
}
