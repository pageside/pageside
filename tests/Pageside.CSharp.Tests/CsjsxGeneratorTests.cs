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
        public static class Index { public static Pageside.CSharp.View Page(Model model) => <p>{model.Name}</p>; }
        """;

    private const string Model = """
        namespace App;
        [Pageside.Page("Index")] public record Model(string Name);
        """;

    [Fact]
    public void A_page_becomes_JavaScript_in_the_app()
    {
        var result = Run(Page, Model);

        Assert.Empty(result.Diagnostics);
        var page = Assert.Single(result.GeneratedTrees, t => t.FilePath.EndsWith("Pages_Index.Page.g.cs")).ToString();
        Assert.Contains("DotNetPage(typeof(global::App.Model), typeof(global::Pageside.CSharp.Pages.Pages_Index))", page);
        Assert.Contains("$.start(data => Index$Page(data.model));", page);
    }

    [Fact]
    public void Only_what_the_page_reads_is_sent_to_the_browser()
    {
        var result = Run(Page, Model.Replace("string Name", "string Name, string Secret"));

        var page = Assert.Single(result.GeneratedTrees, t => t.FilePath.EndsWith("Pages_Index.Page.g.cs")).ToString();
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
        var code = Assert.Single(result.GeneratedTrees, t => t.FilePath.EndsWith("Pages_Index.Page.g.cs")).ToString();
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
        var result = Run(Page.Replace("<p>", "<p {...Pageside.CSharp.Headless.Disclosure().Panel}>"), Model);

        Assert.Empty(result.Diagnostics);
        var page = Assert.Single(result.GeneratedTrees, t => t.FilePath.EndsWith("Pages_Index.Page.g.cs")).ToString();
        Assert.Contains("return (self.panel);", page);
        Assert.Contains("(\"headless\", typeof(global::Pageside.CSharp.Headless).Assembly)", page);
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
        var code = Assert.Single(result.GeneratedTrees, t => t.FilePath.EndsWith("Pages_Index.Page.g.cs")).ToString();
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
        var code = Assert.Single(result.GeneratedTrees, t => t.FilePath.EndsWith("Pages_Index.Page.g.cs")).ToString();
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
    public void Invalid_markup_is_an_error_at_its_place()
    {
        var error = Assert.Single(Run(Page.Replace("</p>", "</b>"), Model).Diagnostics);

        Assert.Equal("CSJSX001", error.Id);
        Assert.Equal("/app/Pages/Index.csjsx", error.Location.GetLineSpan().Path);
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line);
    }

    private static GeneratorDriverRunResult Run(string page, string code)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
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
