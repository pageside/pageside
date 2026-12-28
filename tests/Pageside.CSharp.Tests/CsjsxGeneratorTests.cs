using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Pageside.CSharp.Generator;

namespace Pageside.CSharp.Tests;

public class CsjsxGeneratorTests
{
    private const string Page = """
        namespace App;
        public static class Index { [Pageside.CSharp.Client] public static Pageside.CSharp.View Page(Model model) => <p>{model.Name}</p>; }
        """;

    /// <summary>The same page, when only the server has it.</summary>
    private static readonly string Static = Page.Replace("[Pageside.CSharp.Client] ", "");

    private const string Model = """
        namespace App;
        [Pageside.Page("Index")] public record Model(string Name);
        """;

    [Fact]
    public void A_page_becomes_JavaScript_in_the_app()
    {
        var result = Run(Page, Model);

        Assert.Empty(result.Diagnostics);
        var page = Code(result, "Pages_Index.Page.g.cs");
        Assert.Contains("DotNetPage(typeof(global::App.Model), typeof(global::Pageside.CSharp.Pages.Pages_Index))", page);
        Assert.Contains("$.start(data => Index$Page(data.model));", page);
    }

    [Fact]
    public void Only_what_the_page_reads_is_sent_to_the_browser()
    {
        var result = Run(Page, Model.Replace("string Name", "string Name, string Secret"));

        var page = Code(result, "Pages_Index.Page.g.cs");
        Assert.Contains("json.WritePropertyName(\"Name\")", page);
        Assert.DoesNotContain("Secret", page);
    }

    [Fact]
    public void What_only_the_head_has_is_not_for_the_browser()
    {
        var page = Page.Replace("<p>{model.Name}</p>",
            "<><Pageside.CSharp.Markup.Head><meta name=\"description\" content={model.Secret + System.DateTime.Now} /></Pageside.CSharp.Markup.Head><p>{model.Name}</p></>");
        var result = Run(page, Model.Replace("string Name", "string Name, string Secret"));

        Assert.Empty(result.Diagnostics);
        var code = Code(result, "Pages_Index.Page.g.cs");
        Assert.Contains("$.component(() => null)", code);
        Assert.DoesNotContain("description", code);
        Assert.DoesNotContain("Secret", code);
    }

    [Fact]
    public void The_title_can_not_be_in_the_head_element()
    {
        var page = Page.Replace("<p>{model.Name}</p>",
            "<Pageside.CSharp.Markup.Head><Pageside.CSharp.Markup.Title>{model.Name}</Pageside.CSharp.Markup.Title></Pageside.CSharp.Markup.Head>");

        var error = Assert.Single(Run(page, Model).Diagnostics);

        Assert.StartsWith("Put <Title> outside <Head>.", error.GetMessage());
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public void A_library_can_have_its_own_JavaScript()
    {
        var result = Run(Page.Replace("<p>", "<p title={Charts.Bars.Of(3)}>"), Model, library: """
            [assembly: Pageside.CSharp.JavaScriptModule("charts")]
            [assembly: Pageside.CSharp.JavaScriptModule("maps")]
            namespace Charts;
            public static class Bars
            {
                [Pageside.CSharp.JavaScript("charts.bars(count)")]
                public static string Of(int count) => new('|', count);
            }
            """);

        Assert.Empty(result.Diagnostics);
        var page = Code(result, "Pages_Index.Page.g.cs");
        Assert.Contains("charts.bars(count)", page);
        // Only the file that the page uses.
        Assert.Contains("(\"charts\", typeof(global::Charts.Bars).Assembly)", page);
        Assert.DoesNotContain("maps", page);
    }

    [Fact]
    public void What_the_browser_can_not_do_is_an_error_at_its_place()
    {
        var error = Assert.Single(Run(Page.Replace("{model.Name}", "{System.IO.File.ReadAllText(model.Name)}"), Model).Diagnostics);

        Assert.Equal("CSJSX003", error.Id);
        Assert.Contains("File.ReadAllText", error.GetMessage());
        Assert.Equal("/app/Pages/Index.csjsx", error.Location.GetLineSpan().Path);
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public void A_page_can_not_wait_while_it_is_rendered()
    {
        var page = Page.Replace("=> <p>{model.Name}</p>;", """
            { Load(); return <p onclick={() => Load()}>{model.Name}</p>; }
            static async System.Threading.Tasks.Task Load() => await System.Threading.Tasks.Task.Delay(1);
            """);

        var error = Assert.Single(Run(page, Model).Diagnostics);

        Assert.Equal("'Load' is async, and a page can't wait while it is rendered. Call it in an event or in Effect.", error.GetMessage());
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public void Code_that_does_not_compile_is_left_to_the_compiler() =>
        Assert.Empty(Run(Page.Replace("model.Name", "model.Nmae"), Model).Diagnostics);

    [Fact]
    public void A_page_without_a_page_method_is_an_error()
    {
        var error = Assert.Single(Run(Page.Replace("Page(", "Show("), Model).Diagnostics);

        Assert.Equal("CSJSX002", error.Id);
        Assert.Contains("'public static View Page(App.Model model)'", error.GetMessage());
    }

    [Fact]
    public void A_page_can_call_the_server_and_send_requests()
    {
        var page = Page.Replace("Model model)", "Model model, Actions actions, System.Net.Http.HttpClient http)")
            .Replace("<p>", "<p onclick={actions.Save} ondblclick={() => http.GetAsync(\"/\")}>");
        var result = Run(page, Model + "[Pageside.Server] public class Actions { public System.Threading.Tasks.Task Save() => null!; public System.Threading.Tasks.Task Other() => null!; }");

        Assert.Empty(result.Diagnostics);
        var code = Code(result, "Pages_Index.Page.g.cs");
        Assert.Contains("new(\"Index/Actions.Save\"", code);
        Assert.Contains("usesHttp: true", code);
        Assert.DoesNotContain("Other", code);
    }

    [Fact]
    public void A_page_with_a_form_gets_the_JavaScript_for_it()
    {
        var page = Page.Replace("Model model)", "Model model, Actions actions)")
            .Replace("<p>{model.Name}</p>", "<form {...Pageside.CSharp.Reactive.Form(model, \"\").Element(actions.Save)}></form>");
        var result = Run(page, Model + "[Pageside.Server] public class Actions { public System.Threading.Tasks.Task Save(Model model) => null!; }");

        Assert.Empty(result.Diagnostics);
        var code = Code(result, "Pages_Index.Page.g.cs");
        Assert.Contains(".element(Actions$Save)", code);
        Assert.Contains("(\"form\", typeof(global::Pageside.CSharp.Reactive).Assembly)", code);
    }

    [Theory]
    [InlineData("string name", "name")]
    [InlineData("Model other", "other")]
    [InlineData("ref System.Net.Http.HttpClient http", "http")]
    public void Other_parameters_than_those_are_errors(string parameter, string name)
    {
        var error = Assert.Single(Run(Page.Replace("Model model)", $"Model model, {parameter})"), Model).Diagnostics);

        Assert.Equal("CSJSX002", error.Id);
        Assert.Equal($"'{name}' must be an HttpClient or of a class marked [Server]. Everything else that a page needs is in its view model.", error.GetMessage());
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public void A_page_without_the_mark_has_no_JavaScript()
    {
        // The browser can't do this, but it doesn't have to.
        var result = Run(Static.Replace("{model.Name}", "{System.IO.File.ReadAllText(model.Name)}"), Model);

        Assert.Empty(result.Diagnostics);
        var page = Code(result, "Pages_Index.Page.g.cs");
        Assert.Contains("CsjsxPage<global::App.Model>(\"Index\")", page);
        Assert.DoesNotContain("Script", page);
        Assert.DoesNotContain(result.GeneratedTrees, t => t.ToString().Contains("DotNetIsland"));
    }

    [Fact]
    public void A_component_with_the_mark_gets_JavaScript_and_what_it_reads_of_its_arguments()
    {
        var result = Run(
            Static.Replace("<p>{model.Name}</p>", "<Search model={model} actions={actions} count={2} />").Replace("Model model)", "Model model, Actions actions)")
                .Replace("; }", "; [Pageside.CSharp.Client] static Pageside.CSharp.View Search(Model model, Actions actions, long count) => <p onclick={actions.Save}>{model.Name}{count}</p>; }"),
            Model.Replace("string Name", "string Name, string Secret") + "[Pageside.Server] public class Actions { public System.Threading.Tasks.Task Save() => null!; }");

        Assert.Empty(result.Diagnostics);
        var island = Code(result, "Pages_Index__Search.g.cs");
        Assert.Contains("DotNetIsland(typeof(global::Pageside.CSharp.Pages.Pages_Index__Search))", island);
        Assert.Contains("""$.island(\"Pages.Index.Search\", data => (net.setCulture(data.culture), Index$Search(data.values[0], undefined, BigInt(data.values[2]))));""", island);
        Assert.Contains("json.WritePropertyName(\"Name\")", island);
        Assert.Contains("new(\"Pages.Index.Search/Actions.Save\"", island);
        Assert.DoesNotContain("Secret", island);
        Assert.DoesNotContain("Script", Code(result, "Pages_Index.Page.g.cs"));
        // The page tells that it is one.
        Assert.Contains("""
            => global::Pageside.CSharp.Server.IsStatic ? global::Pageside.CSharp.Server.Island("Pages.Index.Search", () => Search(model, actions, count), model, actions, count) :
            """, Code(result, "Pages_Index.g.cs"));
    }

    [Theory]
    [InlineData("<p onclick={() => { }}>{model.Name}</p>", "An event")]
    [InlineData("<p>{Pageside.CSharp.Reactive.Signal(1)}</p>", "'Signal'")]
    [InlineData("<Part />", "'Signal'")]
    [InlineData("<p {...Pageside.CSharp.Headless.Disclosure().Panel}>{model.Name}</p>", "'Disclosure'")]
    public void What_needs_the_browser_is_an_error_in_the_rest_of_the_page(string content, string what)
    {
        var page = Static.Replace("<p>{model.Name}</p>", content)
            .Replace("; }", "; static Pageside.CSharp.View Part() => <p>{Pageside.CSharp.Reactive.Signal(1).Value}</p>; }");

        var error = Assert.Single(Run(page, Model).Diagnostics);

        Assert.Equal("CSJSX004", error.Id);
        Assert.StartsWith($"{what} needs JavaScript, and the browser gets none for this. Mark the component with [Client]", error.GetMessage());
        Assert.Equal("/app/Pages/Index.csjsx", error.Location.GetLineSpan().Path);
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public void The_server_is_not_called_while_a_page_is_rendered()
    {
        var page = Static.Replace("Model model)", "Model model, System.Net.Http.HttpClient http)").Replace("{model.Name}", "{http.GetStringAsync(\"/\").Result}");

        var error = Assert.Single(Run(page, Model).Diagnostics);

        Assert.Equal("'GetStringAsync' can't be called while the page is rendered. Put what the page shows in its view model.", error.GetMessage());
    }

    [Theory]
    [InlineData("static Pageside.CSharp.View Part(System.Action run)", "'System.Action' can't be sent to the browser.")]
    [InlineData("static Pageside.CSharp.View Part(Pageside.CSharp.View children)", "'Pageside.CSharp.View' can't be sent to the browser.")]
    [InlineData("static Pageside.CSharp.View Part(Pageside.CSharp.Signal<int> count)", "'Pageside.CSharp.Signal<int>' can't be sent to the browser.")]
    [InlineData("static Pageside.CSharp.View Part<T>(T value)", "'Part' can't be generic, since it is marked [Client].")]
    [InlineData("static Pageside.CSharp.View Part(ref int value)", "'Part' can't have ref parameters, since it is marked [Client].")]
    [InlineData("static string Part()", "'Part' must be static and return a View, since it is marked [Client].")]
    public void A_component_with_the_mark_is_only_given_data(string part, string message)
    {
        var error = Assert.Single(Run(Static.Replace("; }", $"; [Pageside.CSharp.Client] {part} => null!; }}"), Model).Diagnostics);

        Assert.Equal("CSJSX003", error.Id);
        Assert.Equal(message, error.GetMessage());
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public void Invalid_markup_is_an_error_at_its_place()
    {
        var error = Assert.Single(Run(Page.Replace("</p>", "</b>"), Model).Diagnostics);

        Assert.Equal("CSJSX001", error.Id);
        Assert.Equal("/app/Pages/Index.csjsx", error.Location.GetLineSpan().Path);
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    private static string Code(GeneratorDriverRunResult result, string file) =>
        Assert.Single(result.GeneratedTrees, t => t.FilePath.EndsWith(file)).ToString();

    private static GeneratorDriverRunResult Run(string page, string code, string? library = null)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(MetadataReference (path) => MetadataReference.CreateFromFile(path))
            .ToList();
        if (library is not null)
        {
            references.Add(CSharpCompilation.Create(
                "Library", [CSharpSyntaxTree.ParseText(library)], references, new(OutputKind.DynamicallyLinkedLibrary)).ToMetadataReference());
        }

        var compilation = CSharpCompilation.Create(
            "App", [CSharpSyntaxTree.ParseText(code)], references, new(OutputKind.DynamicallyLinkedLibrary));
        return CSharpGeneratorDriver
            .Create([new CsjsxGenerator().AsSourceGenerator()], [new PageFile(page)], optionsProvider: new ProjectOptions())
            .RunGenerators(compilation)
            .GetRunResult();
    }

    private sealed class PageFile(string text) : AdditionalText
    {
        public override string Path => "/app/Pages/Index.csjsx";

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text, Encoding.UTF8);
    }

    private sealed class ProjectOptions : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options();
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }

    private sealed class Options : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = "/app/";
            return key == "build_property.ProjectDir";
        }
    }
}
