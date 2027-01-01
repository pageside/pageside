using System.Text;
using System.Text.RegularExpressions;

namespace Pageside.Build;

/// <summary>A view model in Pages/models.ts, and the page that it is for.</summary>
/// <param name="Type">What it is called.</param>
/// <param name="Page">The name of the page, as in <c>[Page]</c>.</param>
/// <param name="Line">Where the type is in models.ts, from 1.</param>
/// <param name="Place">Where the page exports its component, or null when there is no page.</param>
internal sealed partial record PageModels(string Type, string Page, int Line, (int Line, int Column)? Place)
{
    /// <summary>What is said when there is no page.</summary>
    public string Missing => $"Pages/models.ts({Line},1): error : The view model {Type} is for Pages/{Page}.tsx, which is missing or has no default export. "
        + "Write the page, or correct the name in [Page]. If the view model is gone, start the app so that models.ts is written again.";

    /// <summary>Finds the view models that say which page they are for. Those from older versions of Pageside don't.</summary>
    /// <param name="folder">The folder of the app.</param>
    public static IReadOnlyList<PageModels> Read(string folder)
    {
        var file = Path.Combine(folder, "Pages", "models.ts");
        if (!File.Exists(file))
        {
            return [];
        }

        var source = File.ReadAllText(file);
        // A page that has been moved to C# is in the file until the app starts the next time. The C# compiler checks that one.
        return [.. Model().Matches(source).Where(m => !File.Exists(Path.Combine(folder, "Pages", $"{m.Groups["page"].Value}.csjsx"))).Select(m =>
        {
            var page = Path.Combine(folder, "Pages", $"{m.Groups["page"].Value}.tsx");
            return new PageModels(
                m.Groups["type"].Value, m.Groups["page"].Value, BuildErrors.PlaceIn(source, m.Groups["type"].Index).Line,
                File.Exists(page) && File.ReadAllText(page) is var code && DefaultExport().Match(code) is { Success: true } export ? BuildErrors.PlaceIn(code, export.Index) : null);
        })];
    }

    /// <summary>
    /// Checks that each page takes the view model that it is given. Nothing in the app's own files says which one that is, so here is a file
    /// that uses the pages in the same way as the server does.
    /// </summary>
    /// <returns>One error on each line, or nothing.</returns>
    public static async Task<string> CheckAsync(string folder, IReadOnlyList<PageModels> models, CancellationToken cancellationToken)
    {
        const string place = "node_modules/.pageside/types";
        var pages = models.Where(m => m.Place is not null).ToList();
        if (pages.Count == 0)
        {
            return "";
        }

        // What can be wrong with the imports is about the app's settings, and the app's own files have the same errors.
        var code = new StringBuilder("// Made by Pageside, to check that each page takes its view model.\n");
        var lines = new Dictionary<string, PageModels>();
        foreach (var (model, i) in pages.Select((m, i) => (m, i)))
        {
            code.Append($"// @ts-ignore\nimport type {{ {model.Type} as Model{i} }} from '../../../Pages/models.ts'\n")
                .Append($"// @ts-ignore\nimport Page{i} from '../../../Pages/{model.Page}.tsx'\n");
            lines[$"{code.ToString().Count(c => c == '\n') + 1}"] = model;
            code.Append($"void ((model: Model{i}) => <Page{i} {{...model}} />)\n");
        }

        Files.Update(Path.Combine(folder, place, "pages.tsx"), code.ToString());
        Files.Update(Path.Combine(folder, place, "tsconfig.json"), """{ "extends": "../../../tsconfig.json", "files": ["pages.tsx"], "include": [], "references": [] }""");

        var errors = new StringBuilder();
        var isOurs = false;
        foreach (var line in (await TypeCheck.RunAsync(folder, ["-p", $"{place}/tsconfig.json", "--noEmit", "--skipLibCheck"], cancellationToken)).Split('\n'))
        {
            if (line.StartsWith(' '))
            {
                // It tells more about the one before.
                errors.Append(isOurs ? $"{line.TrimEnd()}\n" : "");
                continue;
            }

            var error = Mismatch().Match(line);
            isOurs = lines.TryGetValue(error.Groups["line"].Value, out var model);
            if (isOurs)
            {
                errors.Append($"Pages/{model!.Page}.tsx({model.Place!.Value.Line},{model.Place.Value.Column}): error {error.Groups["code"].Value}: "
                    + $"The page is given the view model {model.Type}, which isn't what it takes. {error.Groups["message"].Value.TrimEnd()}\n");
            }
        }

        return errors.ToString().TrimEnd();
    }

    [GeneratedRegex(@"^/\*\* The view model of Pages/(?<page>.+)\.tsx\. \*/\r?\nexport type (?<type>\S+) =", RegexOptions.Multiline)]
    private static partial Regex Model();

    /// <summary>What makes a file a page.</summary>
    [GeneratedRegex(@"\bexport\s+default\b|\bas\s+default\b")]
    public static partial Regex DefaultExport();

    /// <summary>
    /// The errors about a value that doesn't have the type that it should. Others are about something else, such as TS2559 when a page doesn't
    /// take anything at all.
    /// </summary>
    [GeneratedRegex(@"^node_modules/\.pageside/types/pages\.tsx\((?<line>\d+),\d+\): error (?<code>TS(2322|2739|2740|2741|2769)): (?<message>.*)")]
    private static partial Regex Mismatch();
}
