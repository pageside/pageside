using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Pageside.CSharp.Generator;

namespace Pageside.CSharp.Editor;

/// <summary>Something that is wrong, as the build will say it.</summary>
internal sealed record Problem(LinePositionSpan Span, string Id, string Message, bool IsError);

internal static class Problems
{
    public static async Task<IReadOnlyList<Problem>> FindAsync(Pages pages, Page page, Document document, CancellationToken cancellation)
    {
        var problems = page.Lowering.Errors.Select(e => Problem(page, e.Span, "CSJSX001", e.Message)).ToList();
        var model = (await document.GetSemanticModelAsync(cancellation))!;
        var root = await model.SyntaxTree.GetRootAsync(cancellation);
        foreach (var diagnostic in model.GetDiagnostics(cancellationToken: cancellation).Where(d => d.Severity >= DiagnosticSeverity.Warning))
        {
            var span = diagnostic.Location.SourceSpan;
            // What is wrong with the code around a hole is about the hole.
            var place = page.ToSource(span) ?? page.FirstInSource(span)
                ?? root.FindNode(span).AncestorsAndSelf().Select(n => page.FirstInSource(n.Span)).FirstOrDefault(s => s is not null);
            if (place is { } source && !IsEmptyHole(page, source))
            {
                problems.Add(Problem(page, source, diagnostic.Id, diagnostic.GetMessage(), diagnostic.Severity == DiagnosticSeverity.Error));
            }
        }

        // The generator has nothing to say either before the rest is right.
        if (!problems.Any(p => p.IsError))
        {
            problems.AddRange(InPages(pages, page, document.Project.Id, model.Compilation, cancellation));
        }

        return [.. problems.Distinct()];
    }

    private static Problem Problem(Page page, TextSpan span, string id, string message, bool isError = true) =>
        new(page.Source.Lines.GetLinePositionSpan(span), id, message, isError);

    /// <summary>Whether nothing is written in a hole yet. The markup has an error about that if it is one.</summary>
    private static bool IsEmptyHole(Page page, TextSpan span) =>
        page.Lowering.Parts.Any(p => p.Kind == JsxPartKind.Hole && p.Start <= span.Start && span.End <= p.End
            && page.Source.ToString(TextSpan.FromBounds(p.Start, p.End)).All(c => char.IsWhiteSpace(c) || c == '.'));

    /// <summary>
    /// What can't be JavaScript in what is for the browser, and what does nothing in what only the server has. Which of them something
    /// is depends on the pages that use it.
    /// </summary>
    private static List<Problem> InPages(Pages pages, Page page, ProjectId project, Compilation compilation, CancellationToken cancellation)
    {
        var problems = new List<Problem>();
        var all = pages.InProject(project).ToList();
        var pieces = all.SelectMany(p => p.Lowering.Pieces()).ToDictionary(p => p.Key, p => p.Value);
        var trees = compilation.SyntaxTrees.ToLookup(t => t.FilePath);
        foreach (var user in Users(page, all))
        {
            cancellation.ThrowIfCancellationRequested();
            var tree = trees[user.CodePath].First();
            var model = compilation.GetSemanticModel(tree);
            var file = Path.ChangeExtension(user.Path, null).Replace('\\', '/');
            foreach (var (name, syntax) in Components.Islands(tree.GetRoot(cancellation), file))
            {
                if (Components.Problem(syntax) is { } problem)
                {
                    Report("CSJSX003")(syntax.Identifier.GetLocation(), problem);
                }
                else
                {
                    new Translator(compilation, pieces, Report("CSJSX003")).Island(model.GetDeclaredSymbol(syntax, cancellation)!, name);
                }
            }

            if (Components.Page(tree.GetRoot(cancellation), file) is { } declaration && model.GetDeclaredSymbol(declaration, cancellation) is { IsStatic: true } method)
            {
                if (method.IsClient())
                {
                    new Translator(compilation, pieces, Report("CSJSX003")).Single(method);
                }
                else
                {
                    new StaticCode(compilation, Report("CSJSX004")).Page(method);
                }
            }
        }

        new LostSignals(compilation, [.. all.Select(p => trees[p.CodePath].First())], Report("CSJSX005", isError: false)).File(trees[page.CodePath].First());
        return problems;

        Action<Location, string> Report(string id, bool isError = true) => (location, message) =>
        {
            if (location.SourceTree?.FilePath == page.CodePath && page.FirstInSource(location.SourceSpan) is { } start)
            {
                problems.Add(Problem(page, page.ToSource(location.SourceSpan) ?? start, id, message, isError));
            }
        };
    }

    /// <summary>A file, and those that may use it, also through others.</summary>
    private static IEnumerable<Page> Users(Page page, IReadOnlyList<Page> all)
    {
        var found = new HashSet<Page> { page };
        var next = new Queue<Page>(found);
        while (next.TryDequeue(out var used))
        {
            foreach (var user in all.Where(p => !found.Contains(p) && p.MayUse(used)).ToList())
            {
                found.Add(user);
                next.Enqueue(user);
            }
        }

        return found;
    }
}
