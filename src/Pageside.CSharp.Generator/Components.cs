using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Pageside.CSharp.Generator;

/// <summary>Finds what in a file is a page, and what is an island: a component marked [Client], for a page that only the server has.</summary>
internal static class Components
{
    private const string Server = "global::Pageside.CSharp.Server";

    /// <summary>The method Page in the class with the same name as the file, or null.</summary>
    /// <param name="root">What is in the file.</param>
    /// <param name="file">The path of the file, without extension.</param>
    public static MethodDeclarationSyntax? Page(SyntaxNode root, string file) =>
        root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == file.Substring(file.LastIndexOf('/') + 1))
            .SelectMany(c => c.Members).OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == "Page");

    /// <summary>The islands in a file, and their names. There is only one with the name in the project.</summary>
    public static IEnumerable<(string Name, MethodDeclarationSyntax Method)> Islands(SyntaxNode root, string file)
    {
        var page = Page(root, file)?.Parent;
        return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.AttributeLists.SelectMany(l => l.Attributes).Any(a => Regex.IsMatch(a.Name.ToString(), @"(^|[.:])Client(Attribute)?$")))
            // All of the page is not an island.
            .Where(m => m.Identifier.Text != "Page" || m.Parent != page)
            .GroupBy(m => m.Identifier.Text)
            .SelectMany(g => g.Select((method, i) => ($"{file.Replace('/', '.')}.{g.Key}{(i > 0 ? $"-{i + 1}" : "")}", method)));
    }

    /// <summary>Why a method can't be an island, or null.</summary>
    public static string? Problem(MethodDeclarationSyntax method) =>
        !method.Modifiers.Any(SyntaxKind.StaticKeyword) || !Regex.IsMatch(method.ReturnType.ToString(), @"(^|[.:])View\??$")
            ? $"'{method.Identifier.Text}' must be static and return a View, since it is marked [Client]."
        : method.TypeParameterList is not null || method.Ancestors().OfType<TypeDeclarationSyntax>().Any(t => t.TypeParameterList is not null)
            ? $"'{method.Identifier.Text}' can't be generic, since it is marked [Client]."
        : method.ParameterList.Parameters.Any(p => p.Modifiers.Any(m => !m.IsKind(SyntaxKind.ParamsKeyword) && !m.IsKind(SyntaxKind.ThisKeyword)))
            ? $"'{method.Identifier.Text}' can't have ref parameters, since it is marked [Client]."
        : null;

    /// <summary>
    /// The code for the server, where a component marked [Client] tells that it is an island when the page around it only is there.
    /// Lines stay the same.
    /// </summary>
    public static string ForServer(string code, SyntaxNode root, string file)
    {
        var output = new StringBuilder(code);
        foreach (var (name, method) in Islands(root, file).Where(i => Problem(i.Method) is null).OrderByDescending(i => i.Method.SpanStart))
        {
            var arguments = method.ParameterList.Parameters.Select(p => p.Identifier.Text).ToList();
            var island = $"{Server}.Island({SymbolDisplay.FormatLiteral(name, true)}, () => {method.Identifier.Text}({string.Join(", ", arguments)})"
                + $"{string.Concat(arguments.Select(a => $", {a}"))})";
            if (method.Body is { OpenBraceToken: { IsMissing: false } brace })
            {
                output.Insert(brace.Span.End, $" if ({Server}.IsStatic) return {island};");
            }
            else if (method.ExpressionBody is { ArrowToken: var arrow })
            {
                output.Insert(arrow.Span.End, $" {Server}.IsStatic ? {island} :");
            }
        }

        return output.ToString();
    }
}
