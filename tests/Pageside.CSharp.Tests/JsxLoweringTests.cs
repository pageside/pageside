using Pageside.CSharp.Generator;

namespace Pageside.CSharp.Tests;

public class JsxLoweringTests
{
    [Theory]
    [InlineData("return <p>Hej</p>;", "return Create(X.View0());")]
    [InlineData("x = <a href=\"/\" title={t}>{n + 1}</a>;", "x = Create(X.View0(), () => Show(t), () => Show(n + 1));")]
    [InlineData("x = <b onclick={Save}>{\"}\"}</b>;", "x = Create(X.View0(), () => On(Save), () => Show(\"}\"));")]
    [InlineData("x = <b {...a} id=\"c\">{d}</b>;", "x = Create(X.View0(), () => Spread(a), () => Show(d));")]
    [InlineData("return <p>{/* later */}</p>;", "return Create(X.View0());")]
    [InlineData("x = <p>{a ? 1 : 2}</p>;", "x = Create(X.View0(), () => Show(a ? 1 : 2));")]
    [InlineData("x = <p>{a ? <b/> : c}</p>;", "x = Create(X.View0(), () => When(() => a  , () => Show(Create(X.View1()) ) , () => Show(c)));")]
    public void Turns_markup_into_a_call_with_a_lambda_for_each_hole(string source, string code) =>
        Assert.Equal(code, Short(new JsxLowering(source, "X").Run().ToString()));

    [Theory]
    [InlineData("<br/>", @"$.template(""<br>"", [], true)", "output.Html('<br>');")]
    [InlineData("<><i>$1</i></>", @"$.template(""<i>$1</i>"", [])", "output.Html('<i>$1</i>');")]
    [InlineData("<b title={a}>x{b}</b>", @"$.template(""<b>x<!--$--><!--/--></b>"", [[[0],""attribute"",0,""title""], [[0,1],""hole"",1]], true)",
        "output.Html('<b'); output.Attribute('title', holes[0]()); output.Html('>x'); output.Hole(holes[1], true); output.Html('</b>');")]
    [InlineData("<p>{a}</p>", @"$.template(""<p></p>"", [[[0],""content"",0]], true)", "output.Html('<p>'); output.Hole(holes[0], false); output.Html('</p>');")]
    [InlineData("<b {...a} c>d</b>", @"$.template(""<b c>d</b>"", [[[0],""spread"",0,[""c""]]], true)",
        "output.Html('<b'); output.Spread(holes[0](), 'c'); output.Html(' c>d</b>');")]
    [InlineData("<select {...a} name=\"n\"><option/></select>", @"$.template(""<select name=\""n\""><option></option></select>"", [[[0],""spread"",0,[""name""]]], true)",
        "output.Html('<select'); output.Spread(holes[0](), 'name', 'value');")]
    [InlineData("<textarea {...a}/>", @"$.template(""<textarea></textarea>"", [[[0],""spread"",0,[]]], true)",
        "output.Spread(holes[0](), 'value'); output.Html('>'); output.SpreadValue(holes[0]()); output.Html('</textarea>');")]
    [InlineData("<style>{a}</style>", @"$.template(""<style></style>"", [[[0],""content"",0]], true)", "output.Html('<style>'); output.RawText('style', holes[0]());")]
    [InlineData("<svg><title>{a}</title></svg>", @"$.template(""<svg><title></title></svg>"", [[[0,0],""content"",0]], true)",
        "output.Html('<svg>'); var outer0 = output.Enter('svg'); output.Html('<title>'); output.Hole(holes[0], false); output.Html('</title>'); output.Leave(outer0); output.Html('</svg>');")]
    [InlineData("<path d=\"M\"/>", @"$.template(""<path d=\""M\""></path>"", [], true, true)", "output.Html('<path d=\\\"M\\\"></path>');")]
    public void Writes_a_template_for_the_browser_and_the_server(string markup, string browser, string server)
    {
        var lowering = new JsxLowering($"return {markup};", "X");
        lowering.Run();

        Assert.Contains(server.Replace('\'', '"'), lowering.MarkupClass());
        Assert.Equal(browser, Assert.Single(lowering.Pieces()).Value.Browser());
    }

    [Fact]
    public void A_component_tag_becomes_a_call_with_named_arguments() =>
        Assert.Equal(
            "return Component(() => Row(id: 1, text: \"a\", big: true, children: Create(X.View0())));",
            Short(new JsxLowering("return <Row id={1} text=\"a\" big><i>b</i></Row>;", "X").Run().ToString()));

    [Theory]
    [InlineData("var x = a < b && c > d;")]
    [InlineData("List<string> x = Make<int, string>(1);")]
    [InlineData("var x = \"<p>\" + $\"<b>{a}</b>\" + '<'; // <p>")]
    [InlineData("static T Get<T>() where T : new() => new();")]
    [InlineData("var x = n switch { < 5 => a, <= 9 => b, >5 and <-1 => c, _ => d };")]
    public void Leaves_other_code_alone(string source) => Assert.Equal(source, new JsxLowering(source, "X").Run().ToString());

    [Fact]
    public void Keeps_code_on_its_line()
    {
        const string source = "x = <div\n  class={a}\n>\n  text\n  {b}\n  <Row\n    id={c}\n  />\n</div>;\ny = d;";

        var lines = new JsxLowering(source, "X").Run().ToString().Split('\n');

        Assert.Equal(source.Split('\n').Length, lines.Length);
        Assert.Contains("(a)", lines[1]);
        Assert.Contains("(b)", lines[4]);
        Assert.Contains("id: c", lines[6]);
        Assert.Equal("y = d;", lines[9]);
    }

    [Theory]
    [InlineData("<p classList={x}/>", "Use class or class:name={condition} instead of classList.", "classList")]
    [InlineData("<p textContent={x}/>", "Write the content between the tags instead of in textContent.", "textContent")]
    [InlineData("<p class:big/>", "Expected a condition, as in class:big={true}.", "class:big")]
    [InlineData("<p {x}/>", "Expected an attribute, as in name={value}, or {...attributes} in <p>.", "{x}")]
    [InlineData("<p a={ }/>", "Expected a value between the braces.", "{ }")]
    [InlineData("<Row a={}/>", "Expected a value between the braces.", "{}")]
    [InlineData("<p a=>x</p>", "Expected a quoted value or '{'.", "")]
    [InlineData("<p ?/>", "Expected an attribute or '>' in <p>.", "")]
    [InlineData("<p><b></p>", "<b> is never closed.", "<b")]
    [InlineData("<p></b>", "Expected </p> but found </b>.", "</b")]
    [InlineData("<table><tr/></table>", "Put <tr> in <tbody>.", "<tr")]
    [InlineData("<textarea>a{x}</textarea>", "<textarea> can only have a text or a single value in it. Use {$\"...\"} to put them together.", "<textarea")]
    [InlineData("<p innerHTML={x}>y</p>", "<p> can't have both innerHTML and content.", "<p")]
    public void Says_what_is_wrong_and_where(string markup, string message, string place)
    {
        var source = $"return {markup};";
        var lowering = new JsxLowering(source, "X");
        lowering.Run();

        var error = Assert.Single(lowering.Errors);
        Assert.Equal(message, error.Message);
        Assert.Equal(place, source.Substring(error.Span.Start, error.Span.Length));
    }

    // The browser makes something else of these, so the page wouldn't find its elements.
    [Theory]
    [InlineData("<p>a<div>b</div></p>", "<div> can't be in <p>. The browser ends <p> there, so use <div> in place of <p>.", "<div")]
    [InlineData("<p><b><ul/></b></p>", "<ul> can't be in <p>. The browser ends <p> there, so use <div> in place of <p>.", "<ul")]
    [InlineData("<p>{a ? <h2/> : null}</p>", "<h2> can't be in <p>. The browser ends <p> there, so use <div> in place of <p>.", "<h2")]
    [InlineData("<p>{a switch { 1 => <hr/>, _ => null }}</p>", "<hr> can't be in <p>. The browser ends <p> there, so use <div> in place of <p>.", "<hr")]
    [InlineData("<p>{For(() => a.Where(b => b > 1), c => <p>{c}</p>)}</p>", "<p> can't be in <p>. The browser ends <p> there, so use <div> in place of <p>.", "<p")]
    [InlineData("<a><b><a/></b></a>", "<a> can't be in another <a>.", "<a")]
    [InlineData("<button><i><button/></i></button>", "<button> can't be in another <button>.", "<button")]
    [InlineData("<form><table><tbody><tr><td><form/></td></tr></tbody></table></form>", "<form> can't be in another <form>.", "<form")]
    [InlineData("<ul><li><div><li/></div></li></ul>", "<li> can't be in another <li>.", "<li")]
    [InlineData("<dl><dt><dd/></dt></dl>", "<dd> can't be in <dt>.", "<dd")]
    [InlineData("<h1><h2/></h1>", "<h2> can't be in <h1>.", "<h2")]
    [InlineData("<select><option><option/></option></select>", "<option> can't be in <option>.", "<option")]
    [InlineData("<table>{For(a, b => <tr/>)}</table>", "Put <tr> in <tbody>.", "<tr")]
    [InlineData("<div><td/></div>", "Put <td> in <tr>.", "<td")]
    [InlineData("<table><col/></table>", "Put <col> in <colgroup>.", "<col")]
    [InlineData("<table><tbody><form/></tbody></table>", "<form> can't be directly in <tbody>. The browser moves it out of the table.", "<form")]
    [InlineData("<table><tbody><tr>\n x </tr></tbody></table>", "Text can't be directly in <tr>. Put it in a <td>.", "x")]
    [InlineData("<svg><g><div/></g></svg>", "<div> can't be in <svg>, only in a <foreignObject> there.", "<div")]
    public void Elements_have_to_be_where_the_browser_leaves_them(string markup, string message, string place)
    {
        var source = $"return {markup};";
        var lowering = new JsxLowering(source, "X");
        lowering.Run();

        var error = Assert.Single(lowering.Errors);
        Assert.Equal(message, error.Message);
        Assert.Equal(place, source.Substring(error.Span.Start, error.Span.Length));
    }

    [Theory]
    [InlineData("<div><p/><div><p><b>{a}</b></p></div></div>")]
    [InlineData("<p><button><div/></button><object><p/></object></p>")]
    [InlineData("<p><svg><foreignObject><div/></foreignObject><a><a/></a></svg></p>")]
    [InlineData("<ul><li><ul><li/></ul></li><li/></ul>")]
    [InlineData("<dl><dt/><dd><dl><dt/></dl></dd></dl>")]
    [InlineData("<h1><span><small/></span></h1>")]
    [InlineData("<select><option/><optgroup><option/></optgroup></select>")]
    [InlineData("<table><caption><p/></caption><colgroup><col/></colgroup><thead><tr><th/></tr></thead>\n <tbody>{For(a, b => <tr><td><table><tbody/></table></td></tr>)}</tbody></table>")]
    [InlineData("<template><tr/><td/></template>")]
    // Without an element around it, it depends on where the component is used.
    [InlineData("<tr><td/></tr>")]
    [InlineData("<><li/><dd/></>")]
    // What is around it isn't known here either.
    [InlineData("<p><Dialog><div/></Dialog></p>")]
    [InlineData("<p><Row title={<div/>} /></p>")]
    [InlineData("<li>{Tree(a, b => <li>{b}</li>)}</li>")]
    [InlineData("<p onclick={() => { a.Value = <div/>; }}/>")]
    public void Elements_that_stay_where_they_are_are_fine(string markup)
    {
        var lowering = new JsxLowering($"return {markup};", "X");
        lowering.Run();

        Assert.Empty(lowering.Errors);
    }

    [Fact]
    public void Finds_all_errors_at_once()
    {
        var lowering = new JsxLowering("return <p ref={a}><b></p>;\nvar x = <i on:click={b}>c</i>;", "X");
        lowering.Run();

        Assert.Equal(["ref isn't supported.", "<b> is never closed.", "on:click isn't supported."], lowering.Errors.Select(e => e.Message));
    }

    // What an editor sees while someone writes. The rest of the code has to be as it was.
    [Theory]
    [InlineData("return <;", "return Create(X.View0());")]
    [InlineData("x = For(y, z => <);", "x = For(y, z => Create(X.View0()));")]
    [InlineData("x = For(y, z => <b);", "x = For(y, z => Create(X.View0()));")]
    [InlineData("x = For(y, z => <Row a={b} );", "x = For(y, z => Component(() => Row(a: b)));")]
    [InlineData("x = <p>{}</p>;", "x = Create(X.View0(), () => Show( default!));")]
    [InlineData("x = <p>{a.</p>;", "x = Create(X.View0(), () => Show(a.));")]
    [InlineData("x = <p>{a.<b/></p>;", "x = Create(X.View0(), () => Show(a.));")]
    [InlineData("x = <p>{a. <b/></p>;", "x = Create(X.View0(), () => Show(a. ));")]
    [InlineData("x = a ? < {...b}>c</p> : d;", "x = a ? Create(X.View0(), () => Spread(b)) : d;")]
    [InlineData("x = For(y, z => < a={b}>c</p>);", "x = For(y, z => Create(X.View0(), () => Show(b)));")]
    [InlineData("x = <Row ={a} b={c} />;", "x = Component(() => Row(b: c));")]
    [InlineData("x = <p a={b/>;", "x = Create(X.View0(), () => Show(b/>;))")]
    [InlineData("x = <p>< </p>;", "x = Create(X.View0());")]
    [InlineData("x = <p><b c=</p>; y", "x = Create(X.View0()); y")]
    public void Reads_code_that_is_not_finished(string source, string code) =>
        Assert.Equal(code, Short(new JsxLowering(source, "X", keepsEmptyHoles: true).Run().ToString()));

    [Fact]
    public void Reads_code_with_any_mistake_in_it()
    {
        const string source = """
            return <main class:a={b} {...c}>
                {For(() => d, e => <Row f={e} g="h">{e.I == '}' ? <b onclick={() => J("{")}>&lt;</b> : null}</Row>)}
                {/* k */} <br/><>l</>
            </main>; // <m>
            """;
        for (var i = 0; i < source.Length; i++)
        {
            foreach (var broken in (string[])[source[..i], source.Remove(i, 1), source.Insert(i, "<"), source.Insert(i, "{"), source.Insert(i, "\"")])
            {
                var lowering = new JsxLowering(broken, "X", keepsEmptyHoles: true);
                AssertCopies(broken, lowering.Run());
                lowering.MarkupClass();
                Assert.All(lowering.Errors, e => Assert.InRange(e.Span.End, 0, broken.Length));
                Assert.All(lowering.Parts, p => Assert.InRange(p.End, p.Start, broken.Length));
            }
        }
    }

    [Fact]
    public void Knows_where_each_part_of_the_code_comes_from()
    {
        const string source = "x = <Row a={b}>{c ? (<i d={e} {... f}/>) : <G/>}</Row>; y";

        var code = new JsxLowering(source, "X").Run();

        AssertCopies(source, code);
        Assert.Equal("x = |Row|a|b|c |(|e| f|) |G|; y",
            string.Join("|", code.Copies.Where(c => c.Length > 0).Select(c => source.Substring(c.Source, c.Length))));
    }

    private static void AssertCopies(string source, MappedText code) =>
        Assert.All(code.Copies, c => Assert.Equal(source.Substring(c.Source, c.Length), code.ToString().Substring(c.Start, c.Length)));

    private static string Short(string code) => code.Replace("global::Pageside.CSharp.Markup.", "").Replace("global::", "");
}
