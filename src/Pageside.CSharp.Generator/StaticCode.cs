using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Pageside.CSharp.Generator;

/// <summary>
/// Goes through what a page uses when only the server has it. All of C# works there, but what is for the browser does nothing, so
/// that is an error.
/// </summary>
internal sealed class StaticCode(Compilation compilation, Action<Location, string> report)
{
    private const string Advice = "Mark the component with [Client], or the method Page if all of the page needs it.";

    private readonly HashSet<(SyntaxTree Tree, TextSpan Span, bool IsClient)> _seen = [];
    private readonly Queue<(SyntaxNode Syntax, bool IsClient)> _work = new();
    private readonly HashSet<SyntaxTree> _trees = [];

    /// <summary>The files that the page has code from, also in its islands.</summary>
    public IEnumerable<string> Files => _trees.Select(t => t.GetRoot().GetLocation().GetMappedLineSpan().Path);

    /// <summary>Goes through a page, and everything in the project that it uses.</summary>
    public void Page(IMethodSymbol page)
    {
        Add(page, isClient: false);
        while (_work.Count > 0)
        {
            var (syntax, isClient) = _work.Dequeue();
            _trees.Add(syntax.SyntaxTree);
            if (compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax) is { } operation)
            {
                Visit(operation, isClient);
            }
        }
    }

    private void Add(ISymbol? member, bool isClient)
    {
        member = member?.OriginalDefinition;
        member = (member as IMethodSymbol)?.PartialImplementationPart ?? member;
        foreach (var place in member?.DeclaringSyntaxReferences ?? [])
        {
            isClient |= member!.IsClient();
            if (_seen.Add((place.SyntaxTree, place.Span, isClient)) && Code(place.GetSyntax()) is { } syntax)
            {
                _work.Enqueue((syntax, isClient));
            }
        }
    }

    /// <summary>What runs when a member is used, or null.</summary>
    private static SyntaxNode? Code(SyntaxNode syntax) => syntax switch
    {
        VariableDeclaratorSyntax field => field.Initializer,
        PropertyDeclarationSyntax property => property.Initializer,
        // The parameters after the name of a class.
        TypeDeclarationSyntax or ParameterSyntax => null,
        _ => syntax,
    };

    private void Visit(IOperation operation, bool isClient)
    {
        switch (operation)
        {
            case IInvocationOperation { TargetMethod: var method } call:
                if (!isClient && Problem(method, call) is { } problem)
                {
                    report(call.Syntax.GetLocation(), problem);
                    return;
                }

                if (method.MethodKind != MethodKind.LocalFunction)
                {
                    Add(method, isClient);
                }

                break;
            case IMethodReferenceOperation { Method: { MethodKind: not MethodKind.LocalFunction } method }:
                Add(method, isClient);
                break;
            case IPropertyReferenceOperation { Property: var property }:
                Add(property.GetMethod, isClient);
                Add(property.SetMethod, isClient);
                Add(property.IsStatic ? property : null, isClient);
                break;
            case IFieldReferenceOperation { Field: { IsStatic: true, IsConst: false } field }:
                Add(field, isClient);
                break;
            case IObjectCreationOperation { Constructor: { } constructor }:
                Add(constructor, isClient);
                foreach (var member in constructor.ContainingType.Data())
                {
                    Add(member, isClient);
                }

                break;
        }

        foreach (var child in operation.ChildOperations)
        {
            Visit(child, isClient);
        }
    }

    private static string? Problem(IMethodSymbol method, IInvocationOperation call)
    {
        if (method is { MethodKind: MethodKind.LocalFunction } && method.IsClient())
        {
            return $"'{method.Name}' can't be marked [Client], since it is inside another method.";
        }

        if ((call.Instance ?? (method.IsExtensionMethod ? call.Arguments[0].Value : null))?.Type is { } type && type.IsForBrowser())
        {
            return $"'{method.Name}' can't be called while the page is rendered. Put what the page shows in its view model.";
        }

        var what = method.ContainingType.ToDisplayString() switch
        {
            "Pageside.CSharp.Markup" when method.Name == "On" => "An event",
            "Pageside.CSharp.Reactive" => $"'{method.Name}'",
            _ when Translator.OwnJavaScript(method) is { } code && Translator.ModulesIn(method, code).Any() => $"'{method.Name}'",
            _ => null,
        };
        return what is null ? null : $"{what} needs JavaScript, and the browser gets none for this. {Advice}";
    }
}
