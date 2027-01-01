using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Pageside.CSharp.Generator;

/// <summary>
/// Turns each .csjsx file into C#, and what is marked [Client] into JavaScript for the browser as well. The JavaScript becomes a
/// string in the app, so there is nothing else to build or publish.
/// </summary>
[Generator]
public sealed class CsjsxGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor InvalidMarkup = Rule("CSJSX001", "Invalid markup");
    private static readonly DiagnosticDescriptor MissingPage = Rule("CSJSX002", "Missing page method");
    private static readonly DiagnosticDescriptor NotInBrowser = Rule("CSJSX003", "Not available in the browser");
    private static readonly DiagnosticDescriptor OnlyInBrowser = Rule("CSJSX004", "Only for the browser");
    private static readonly DiagnosticDescriptor LostSignal = Rule("CSJSX005", "Doesn't change with a signal", DiagnosticSeverity.Warning);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var project = context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
            options.GlobalOptions.TryGetValue("build_property.ProjectDir", out var directory) ? directory : "");
        var files = context.AdditionalTextsProvider
            .Where(static file => file.Path.EndsWith(".csjsx"))
            .Combine(project)
            .Select(static (input, cancellation) => SourceFile.Read(input.Left, input.Right, cancellation));
        context.RegisterSourceOutput(files, static (output, file) => file.AddTo(output));

        var styles = context.AdditionalTextsProvider
            .Where(static file => file.Path.EndsWith(".css"))
            .Select(static (file, cancellation) => (file.Path, Text: file.GetText(cancellation)?.ToString() ?? ""));
        var models = context.SyntaxProvider.ForAttributeWithMetadataName(
            "Pageside.PageAttribute",
            static (_, _) => true,
            static (syntax, _) => (
                Page: syntax.Attributes[0].ConstructorArguments[0].Value as string,
                Type: syntax.TargetSymbol.ToDisplayString(),
                File: syntax.Attributes[0].ApplicationSyntaxReference?.SyntaxTree.FilePath ?? "",
                Place: syntax.Attributes[0].ApplicationSyntaxReference?.GetSyntax().GetLocation().GetLineSpan().Span ?? default));
        context.RegisterImplementationSourceOutput(
            files.Collect().Combine(styles.Collect()).Combine(models.Collect()).Combine(context.CompilationProvider),
            static (output, input) =>
            {
                var (((files, styles), models), compilation) = input;
                if (files.IsEmpty)
                {
                    return;
                }

                // The other files can use each other, and what they are turned into isn't in the compilation yet.
                var options = (CSharpParseOptions)compilation.SyntaxTrees.First().Options;
                var trees = files.Where(f => f.Code is not null)
                    .SelectMany(f => new[] { (Text: f.Code!.ToString(), Path: f.CodePath), (Text: f.Markup!, Path: "") })
                    .Select(f => CSharpSyntaxTree.ParseText(f.Text, options, f.Path, cancellationToken: output.CancellationToken));
                compilation = compilation.AddSyntaxTrees(trees);
                var pieces = files.SelectMany(f => f.Pieces).ToDictionary(p => p.Key, p => p.Value);
                var reports = new Reports(output, files);
                var paths = new HashSet<string>(files.Select(f => f.CodePath));
                var signals = new LostSignals(compilation, [.. compilation.SyntaxTrees.Where(t => paths.Contains(t.FilePath))], reports.Of(LostSignal));
                foreach (var file in files)
                {
                    if (file.Code is null)
                    {
                        continue;
                    }

                    AddIslands(output, compilation, file, pieces, reports);
                    signals.File(compilation.SyntaxTrees.First(t => t.FilePath == file.CodePath));
                    if (models.FirstOrDefault(m => $"Pages/{m.Page}" == file.Name) is { Page: { } name } model)
                    {
                        AddPage(output, compilation, file, name, model.Type, pieces, styles, reports);
                    }
                }

                // With that package, it can be a page in React. Then Pageside.Build looks for it.
                if (!compilation.ReferencedAssemblyNames.Any(r => r.Name == "Pageside.JavaScript"))
                {
                    foreach (var (name, type, path, place) in models.Where(m => files.All(f => f.Name != $"Pages/{m.Page}")))
                    {
                        output.ReportDiagnostic(Diagnostic.Create(MissingPage, Location.Create(path, default, place), $"Pages/{name}.csjsx is missing. It should show '{type}'."));
                    }
                }
            });
    }

    private static void AddPage(
        SourceProductionContext output, Compilation compilation, SourceFile file, string name, string modelName,
        IReadOnlyDictionary<string, Piece> pieces, ImmutableArray<(string Path, string Text)> styles, Reports reports)
    {
        var model = compilation.GetTypeByMetadataName(modelName);
        var method = file.PageClass is null ? null : compilation.GetTypeByMetadataName(file.PageClass)?.GetMembers("Page").OfType<IMethodSymbol>()
            .FirstOrDefault(m => m is { IsStatic: true, Parameters.Length: > 0 } && SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, model));
        if (method is null || model is null)
        {
            output.ReportDiagnostic(Diagnostic.Create(MissingPage, file.Start,
                $"The page needs a static class '{Path.GetFileName(file.Name)}' with the method 'public static View Page({modelName} model)'."));
            return;
        }

        foreach (var parameter in method.Parameters.Skip(1).Where(p => p.RefKind != RefKind.None || !p.Type.IsForBrowser()))
        {
            output.ReportDiagnostic(Diagnostic.Create(MissingPage, reports.Mapped(parameter.Locations[0]),
                $"'{parameter.Name}' must be an HttpClient or of a class marked [Server]. Everything else that a page needs is in its view model."));
            return;
        }

        (string BaseClass, string Members, IEnumerable<string> Files) page;
        if (!method.IsClient())
        {
            var code = new StaticCode(compilation, reports.Of(OnlyInBrowser));
            code.Page(method);
            page = ($"CsjsxPage<global::{modelName}>({Literal(name)})", "", code.Files);
        }
        else if (Translate(compilation, pieces, reports, name, t => t.Page(method, model, name.Replace('/', '.'))) is var (arguments, members, files))
        {
            page = ($"CsjsxClientPage<global::{modelName}>({arguments})", members, files);
        }
        else
        {
            return;
        }

        // A component's CSS comes along with the component.
        var style = string.Concat(page.Files.Where(f => f.EndsWith(".csjsx")).Reverse()
            .SelectMany(f => styles.Where(s => s.Path == Path.ChangeExtension(f, ".css"))).Select(s => s.Text.TrimEnd() + "\n"));
        output.AddSource($"{file.Id}.Page.g.cs", $$"""
            #nullable enable
            [assembly: global::Pageside.DotNetPage(typeof(global::{{modelName}}), typeof(global::Pageside.CSharp.Pages.{{file.Id}}))]

            namespace Pageside.CSharp.Pages;

            internal sealed class {{file.Id}}() : global::Pageside.CSharp.{{page.BaseClass}}
            {
                protected override string Style => {{Literal(style)}};

                protected override global::Pageside.CSharp.View Page(global::{{modelName}} model) => global::{{file.PageClass}}.Page(model{{string.Concat(method.Parameters.Skip(1).Select(p => $", InBrowser<{p.Type.ToDisplayString(ModelJson.FullName)}>()"))}});{{Indented(page.Members)}}
            }

            """);
    }

    /// <summary>Adds the components in a file that are marked [Client].</summary>
    private static void AddIslands(
        SourceProductionContext output, Compilation compilation, SourceFile file, IReadOnlyDictionary<string, Piece> pieces, Reports reports)
    {
        var tree = compilation.SyntaxTrees.First(t => t.FilePath == file.CodePath);
        foreach (var (name, syntax) in Components.Islands(tree.GetRoot(output.CancellationToken), file.Name))
        {
            if (Components.Problem(syntax) is { } problem)
            {
                reports.Of(NotInBrowser)(syntax.Identifier.GetLocation(), problem);
                continue;
            }

            var method = compilation.GetSemanticModel(tree).GetDeclaredSymbol(syntax, output.CancellationToken)!;
            if (Translate(compilation, pieces, reports, name, t => t.Island(method, name)) is not var (arguments, members, _))
            {
                continue;
            }

            var id = $"{file.Id}__{name.Substring(file.Name.Length + 1).Replace('-', '_')}";
            output.AddSource($"{id}.g.cs", $$"""
                #nullable enable
                [assembly: global::Pageside.DotNetIsland(typeof(global::Pageside.CSharp.Pages.{{id}}))]

                namespace Pageside.CSharp.Pages;

                internal sealed class {{id}}() : global::Pageside.CSharp.CsjsxIsland({{arguments}})
                {{{Indented(members)}}
                }

                """);
        }
    }

    /// <summary>Makes JavaScript of a page or an island, or gives null when it can't be done.</summary>
    /// <returns>What the base class needs to know, what the class has in it, and the files that the code is from.</returns>
    private static (string Arguments, string Members, IEnumerable<string> Files)? Translate(
        Compilation compilation, IReadOnlyDictionary<string, Piece> pieces, Reports reports, string name,
        Func<Translator, (string Script, string Members)> translate)
    {
        var hasErrors = false;
        var report = reports.Of(NotInBrowser);
        var translator = new Translator(compilation, pieces, (location, message) =>
        {
            hasErrors = true;
            report(location, message);
        });
        var (script, members) = translate(translator);
        if (hasErrors || translator.HasInvalidCode)
        {
            // It isn't there without its JavaScript. The C# compiler tells what is wrong, if it isn't told already.
            return null;
        }

        var modules = string.Concat(translator.Modules.Select(m =>
            $", ({Literal(m.Key)}, typeof({m.Value.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}).Assembly)"));
        var arguments = $"\n    {Literal(name)}, usesDotNet: {Has(@"\bnet\.")}, usesCulture: {Has(@"\bnet\.setCulture\(")}, usesHttp: {Has(@"\$http\.")}{modules}";
        return (arguments, $"protected override string Script => {Literal(script)};\n\n{members}", translator.Files);

        string Has(string used) => Regex.IsMatch(script, used) ? "true" : "false";
    }

    private static string Indented(string members) => Regex.Replace($"\n\n{members}".TrimEnd(), @"\n(?!\r?\n)", "\n    ");

    private static string Literal(string text) => SymbolDisplay.FormatLiteral(text, true);

    private static DiagnosticDescriptor Rule(string id, string title, DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
        new(id, title, "{0}", "Csjsx", severity, isEnabledByDefault: true);

    /// <summary>Tells what is wrong, at the place in the .csjsx file.</summary>
    private sealed class Reports(SourceProductionContext output, ImmutableArray<SourceFile> files)
    {
        private readonly HashSet<string> _reported = [];

        /// <summary>Tells about each error once, though several pages can have the same component.</summary>
        public Action<Location, string> Of(DiagnosticDescriptor kind) => (location, message) =>
        {
            location = Mapped(location);
            if (_reported.Add($"{location.GetLineSpan()} {message}"))
            {
                output.ReportDiagnostic(Diagnostic.Create(kind, location, message));
            }
        };

        /// <summary>The place in the file that someone has written, for one in the C# that it was turned into.</summary>
        public Location Mapped(Location location) =>
            files.FirstOrDefault(f => f.Code is not null && f.CodePath == location.SourceTree?.FilePath)?.PlaceOf(location.SourceSpan) is { } place ? place
                : location.GetMappedLineSpan() is { HasMappedPath: true } span ? Location.Create(span.Path, default, span.Span) : location;
    }

    /// <summary>A .csjsx file, turned into C#.</summary>
    /// <param name="Path">Where the file is.</param>
    /// <param name="Name">The path from the project, without extension.</param>
    /// <param name="Id">The name as an identifier.</param>
    /// <param name="Source">What is in it.</param>
    /// <param name="Code">The C#, or null when the markup is invalid.</param>
    /// <param name="ServerCode">The C# for the server, where an island tells that it is one.</param>
    /// <param name="Markup">The class that the C# calls in place of markup.</param>
    /// <param name="Pieces">The pieces of markup, by the methods in that class.</param>
    /// <param name="PageClass">The class with the same name as the file, if it has a Page method.</param>
    /// <param name="Errors">What is wrong with the markup, and where.</param>
    private sealed record SourceFile(
        string Path, string Name, string Id, SourceText Source, MappedText? Code, string? ServerCode, string? Markup, ImmutableArray<KeyValuePair<string, Piece>> Pieces,
        string? PageClass, ImmutableArray<(string Message, LinePositionSpan Span)> Errors)
    {
        public static SourceFile Read(AdditionalText file, string projectDirectory, CancellationToken cancellation)
        {
            var source = file.GetText(cancellation)!;
            var name = file.Path.StartsWith(projectDirectory) ? file.Path.Substring(projectDirectory.Length) : file.Path;
            name = System.IO.Path.ChangeExtension(name, null).Replace('\\', '/').TrimStart('/');
            var id = new string([.. name.Select(c => char.IsLetterOrDigit(c) ? c : '_')]);
            var lowering = new JsxLowering(source.ToString(), $"{id}_Markup");
            var mapped = lowering.Run();
            var code = mapped.ToString();
            if (lowering.Errors.Count > 0)
            {
                return new(file.Path, name, id, source, null, null, null, [], null,
                    [.. lowering.Errors.Select(e => (e.Message, source.Lines.GetLinePositionSpan(e.Span)))]);
            }

            var root = CSharpSyntaxTree.ParseText(code, cancellationToken: cancellation).GetCompilationUnitRoot(cancellation);
            return new(
                file.Path, name, id, source, new MappedText().Add(WithLines("")).Add(mapped), WithLines(Components.ForServer(code, root, name)),
                $"#nullable enable\n{lowering.MarkupClass()}",
                [.. lowering.Pieces()],
                Components.Page(root, name)?.Parent is ClassDeclarationSyntax page ? FullName(page) : null,
                []);

            string WithLines(string code) => $"#nullable enable\n#line 1 \"{file.Path}\"\n{code}";
        }

        /// <summary>What the file with <see cref="Code"/> is called in the compilation.</summary>
        public string CodePath => $"{Id}.g.cs";

        public Location Start => Location.Create(Path, default, default);

        /// <summary>The place in the file for one in <see cref="Code"/>, or null if that is about something that was added.</summary>
        public Location? PlaceOf(TextSpan code) =>
            (Code!.ToSource(code) ?? Code.FirstInSource(code)) is { } span ? Location.Create(Path, span, Source.Lines.GetLinePositionSpan(span)) : null;

        public void AddTo(SourceProductionContext output)
        {
            if (Code is not null)
            {
                output.AddSource(CodePath, SourceText.From(ServerCode!, Encoding.UTF8));
                output.AddSource($"{Id}.Markup.g.cs", SourceText.From(Markup!, Encoding.UTF8));
            }

            foreach (var (message, span) in Errors)
            {
                output.ReportDiagnostic(Diagnostic.Create(InvalidMarkup, Location.Create(Path, default, span), message));
            }
        }

        private static string FullName(ClassDeclarationSyntax type) =>
            string.Join(".", type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString())
                .Append(type.Identifier.Text));
    }
}
