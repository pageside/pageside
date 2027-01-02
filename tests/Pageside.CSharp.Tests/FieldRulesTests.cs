using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Pageside.Engine;

namespace Pageside.CSharp.Tests;

/// <summary>Checks that the rules of a form say the same in the browser as on the server.</summary>
public class FieldRulesTests
{
    public static TheoryData<string> Cultures => ["sv-SE", "en-US"];

    /// <summary>What a user writes in the fields, in this order.</summary>
    private static readonly (string Property, string[] Contents)[] s_written =
    [
        (nameof(Ruled.Name), ["", " ", "\t\n", "a", "ab", "abcde", "abcdef", "💡💡", "💡💡💡"]),
        (nameof(Ruled.Loose), ["", "  ", "abc", "abcd"]),
        (nameof(Ruled.Short), ["", "abcd", "abcde"]),
        (nameof(Ruled.Long), ["", "a", "ab", "abc"]),
        (nameof(Ruled.Mail), ["", "a", "a@b", "@", "@b", "a@", "a@b@c", "å ä@ö", "a@b\n", "a\r@b", "a@b"]),
        (nameof(Ruled.Again), ["", "a@b", "A@b"]),
        (nameof(Ruled.Translated), ["", "x"]),
        (nameof(Ruled.Count), ["0", "1", "9", "10", "-5"]),
        (nameof(Ruled.Optional), ["", "1", "2", "3", "4"]),
        (nameof(Ruled.Large), ["0", "5", "6", "9007199254740993"]),
        (nameof(Ruled.Rounded), ["", "0.5", "0.50000001", "0.51", "1", "8.5", "9.4", "9.49999", "9.5", "10"]),
        (nameof(Ruled.Even), ["1.49", "1.5", "2", "8.5", "8.50001", "9"]),
        (nameof(Ruled.Between), ["2", "2.4", "2.5", "2.6", "3", "7.4", "7.5", "7.6", "8"]),
        (nameof(Ruled.Price), ["", "0", "0.01", "0.010", "0.009999", "99.49", "99.5", "99.50"]),
        (nameof(Ruled.Exact), ["0.1", "0.10", "0.0999999999999", "1000.00", "1000.01"]),
        (nameof(Ruled.Size), ["0.4", "0.5", "1e300"]),
        (nameof(Ruled.Weight), ["0.25", "0.2", "100", "100.5"]),
        (nameof(Ruled.Day), ["", "2025-12-31", "2026-01-01", "2026-12-31", "2027-01-01"]),
        (nameof(Ruled.Clock), ["", "07:59", "08:00", "17:00", "17:00:01"]),
        (nameof(Ruled.When), ["", "2025-12-31T23:59:59", "2026-01-01T00:00", "2026-06-30T12:00", "2026-06-30T12:01"]),
        (nameof(Ruled.State), ["Draft", "Sent", "Paid", "Lost"]),
        (nameof(Ruled.Choice), ["Draft", "Sent", "Paid", "Lost"]),
        (nameof(Ruled.Answer), ["", "true", "false"]),
        (nameof(Ruled.Number), ["0", "1", "1.0", "2.5"]),
        (nameof(Ruled.User), ["", "admin", "Admin", "me"]),
        (nameof(Ruled.Amount), ["", "13"]),
    ];

    [Theory]
    [MemberData(nameof(Cultures))]
    public void What_is_written_is_as_wrong_in_the_browser_as_on_the_server(string culture) => In(culture, () =>
    {
        var engine = CreateForm([.. s_written.Select(w => w.Property)], start: "{}");
        engine.Execute("""
            globalThis.write = (i, text) => {
              fields[i].input.oninput({ currentTarget: { value: text } })
              fields[i].check()
              return fields[i].message
            }
            """);
        var written = s_written.SelectMany((w, i) => w.Contents.Select(text => (w.Property, text, (string?)engine.Invoke("write", (double)i, text)))).ToList();
        var expected = s_written.SelectMany(w => w.Contents.Select(text => (w.Property, text, (string?)OnServer(w.Property, Parse(w.Property, text)))));

        Assert.Equal(expected, written);
        // Each of them has something that is right, and something that isn't.
        Assert.Equal(s_written.Length * 2, written.Select(w => (w.Property, w.Item3 == "")).Distinct().Count());
    });

    [Fact]
    public void A_checkbox_that_must_be_checked_is_wrong_otherwise() => In("en-US", () =>
    {
        string[] properties = [nameof(Ruled.Agrees), nameof(Ruled.Accepts)];
        foreach (var isChecked in new[] { false, true })
        {
            var engine = CreateForm(properties, $"{{ Agrees: {(isChecked ? "true" : "false")}, Accepts: {(isChecked ? "true" : "false")} }}");
            Assert.Equal(properties.Select(p => OnServer(p, isChecked)), properties.Select((_, i) => Checked(engine, i)));
        }

        Assert.NotEqual("", OnServer(nameof(Ruled.Agrees), false));
    });

    [Theory]
    [InlineData("a.pdf", 10, "application/pdf")]
    [InlineData("a.PDF", 11, "")]
    [InlineData("pdf", 1, "")]
    [InlineData("a.txt", 1, "text/plain; charset=utf-8")]
    [InlineData("a.html", 1, "TEXT/HTML")]
    [InlineData("a", 1, "image/png")]
    [InlineData("a", 1, "imagery/png")]
    [InlineData("a", 1, "application/zip")]
    [InlineData("a", 1, "application/zip2")]
    [InlineData("a", 1, "")]
    public void A_file_is_as_wrong_in_the_browser_as_on_the_server(string name, int size, string type) => In("sv-SE", () =>
    {
        var file = new FormFile(Stream.Null, 0, size, "", name) { Headers = new HeaderDictionary(), ContentType = type is "" ? "application/octet-stream" : type };
        var small = new FormFile(Stream.Null, 0, 1, "", "b.pdf") { Headers = new HeaderDictionary(), ContentType = "application/pdf" };
        string InScript(string name, long size, string type) => $"{{ name: {Json(name)}, size: {size}, type: {Json(type)} }}";
        string[] properties = [nameof(Ruled.File), nameof(Ruled.Files)];

        var engine = CreateForm(properties, $"{{ File: {InScript(name, size, type)}, Files: [{InScript("b.pdf", 1, "application/pdf")}, {InScript(name, size, type)}] }}");
        Assert.Equal([OnServer(nameof(Ruled.File), file), OnServer(nameof(Ruled.Files), new[] { small, file })], [Checked(engine, 0), Checked(engine, 1)]);

        engine = CreateForm(properties, $"{{ File: null, Files: [{string.Join(", ", Enumerable.Repeat(InScript("b.pdf", 1, ""), 3))}] }}");
        Assert.Equal([OnServer(nameof(Ruled.File), null), OnServer(nameof(Ruled.Files), new[] { small, small, small })], [Checked(engine, 0), Checked(engine, 1)]);
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void A_list_is_as_wrong_in_the_browser_as_on_the_server(int count) => In("en-US", () =>
    {
        string[] properties = [nameof(Ruled.Lines), nameof(Ruled.Words)];
        var engine = CreateForm(properties, $"{{ Lines: {Json(new int[count])}, Words: {Json(new string[count])} }}");

        Assert.Equal([OnServer(nameof(Ruled.Lines), new List<int>(new int[count])), OnServer(nameof(Ruled.Words), new string[count])], [Checked(engine, 0), Checked(engine, 1)]);
    });

    [Theory]
    [InlineData(nameof(Ruled.Code), "x")]
    [InlineData(nameof(Ruled.Own), "")]
    [InlineData(nameof(Ruled.Inherited), "")]
    [InlineData(nameof(Ruled.Text), "50")]
    [InlineData(nameof(Ruled.Unlike), "50")]
    public void The_rest_is_left_to_the_server(string property, string content) => In("en-US", () =>
    {
        Assert.NotEqual("", OnServer(property, Parse(property, content)));
        Assert.Equal("[[]]", Rules([property]));
    });

    [Fact]
    public void A_property_that_is_not_there_has_no_rules()
    {
        using var output = new MemoryStream();
        using (var json = new Utf8JsonWriter(output))
        {
            FieldRules.Write(json, [(null, "Name"), (typeof(Ruled), "Other")]);
        }

        Assert.Equal("[[],[]]", Encoding.UTF8.GetString(output.ToArray()));
    }

    private static string? Checked(JsEngine engine, int field) => (string?)engine.Execute($"fields[{field}].check(); fields[{field}].message");

    /// <summary>A form with fields for some properties, or the rows for the last two.</summary>
    private static JsEngine CreateForm(string[] properties, string start) => Translation.CreateForm($$"""
        public static class Test
        {
            public static object[] Run(Form<{{nameof(Pageside)}}.CSharp.Tests.Ruled> form) =>
                [{{string.Join(", ", properties.Select(p => $"form.{(p is nameof(Ruled.Lines) or nameof(Ruled.Words) ? "List" : "Field")}(r => r.{p})"))}}];
        }
        """, start, Rules(properties), CultureInfo.CurrentCulture);

    private static string Rules(string[] properties)
    {
        using var output = new MemoryStream();
        using (var json = new Utf8JsonWriter(output))
        {
            FieldRules.Write(json, [.. properties.Select(p => ((Type?)typeof(Ruled), p))]);
        }

        return Encoding.UTF8.GetString(output.ToArray());
    }

    /// <summary>What .NET says about a value. The property that another is compared to has what is written there last.</summary>
    private static string OnServer(string property, object? value)
    {
        var errors = new List<ValidationResult>();
        Validator.TryValidateProperty(value, new(new Ruled { Mail = s_written.First(w => w.Property == nameof(Ruled.Mail)).Contents[^1] }) { MemberName = property }, errors);
        return string.Join(" ", errors.Select(e => e.ErrorMessage));
    }

    private static object? Parse(string property, string content)
    {
        var type = typeof(Ruled).GetProperty(property)!.PropertyType;
        return type == typeof(string) ? content is "" && property is nameof(Ruled.Loose) or nameof(Ruled.Mail) ? null : content
            : content == "" ? null : TypeDescriptor.GetConverter(type).ConvertFromInvariantString(content);
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    private static void In(string culture, Action run)
    {
        var (before, beforeTexts) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            run();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (before, beforeTexts);
        }
    }
}

public enum RuledState { Draft, Sent, Paid, Lost }

/// <summary>The rules that a property can have, for fields of all types.</summary>
public class Ruled
{
    [StringLength(5, MinimumLength = 2), Required] public string Name { get; set; } = "";
    [Required(AllowEmptyStrings = true), MaxLength(3)] public string? Loose { get; set; }
    [MaxLength(4), DeniedValues("")] public string Short { get; set; } = "";
    [Length(1, 2)] public string Long { get; set; } = "";
    [Display(Name = "E-mail"), EmailAddress] public string? Mail { get; set; }
    [Compare(nameof(Mail)), MinLength(1)] public string Again { get; set; } = "";
    [Required(ErrorMessageResourceType = typeof(RuledTexts), ErrorMessageResourceName = nameof(RuledTexts.Missing))] public string Translated { get; set; } = "";
    [Range(1, 9)] public int Count { get; set; }
    [AllowedValues(1, 3L, 4, null), Display(Name = nameof(RuledTexts.Number), ResourceType = typeof(RuledTexts))] public int? Optional { get; set; }
    [Range(1, 5.5)] public long Large { get; set; }
    [Range(1, 9)] public decimal? Rounded { get; set; }
    [Range(2, 8)] public double Even { get; set; }
    [Range(2, 8, MinimumIsExclusive = true, MaximumIsExclusive = true)] public double Between { get; set; }
    [Range(0.01, 99.5, MaximumIsExclusive = true, ErrorMessage = "{0} is from {1}, and less than {2}.")] public decimal? Price { get; set; }
    [Range(typeof(decimal), "0.10", "1000", ParseLimitsInInvariantCulture = true)] public decimal Exact { get; set; }
    [Range(0.5, double.PositiveInfinity)] public double Size { get; set; }
    [Range(0.25, 100)] public float Weight { get; set; }
    [Range(typeof(DateOnly), "2026-01-01", "2026-12-31")] public DateOnly? Day { get; set; }
    [Range(typeof(TimeOnly), "08:00", "17:00")] public TimeOnly? Clock { get; set; }
    [Range(typeof(DateTime), "2026-01-01", "2026-06-30 12:00")] public DateTime? When { get; set; }
    [Range(1, 2)] public RuledState State { get; set; }
    [AllowedValues(RuledState.Draft, RuledState.Lost)] public RuledState Choice { get; set; }
    [Required, DeniedValues(false)] public bool? Answer { get; set; }
    [DeniedValues(1.0, 2)] public double Number { get; set; }
    [DeniedValues("admin", "root")] public string User { get; set; } = "";
    /// <summary>An attribute can't have a decimal, so nothing is allowed but null.</summary>
    [AllowedValues(13, null)] public decimal? Amount { get; set; }
    [Range(typeof(bool), "true", "true", ErrorMessage = "You have to agree.")] public bool Agrees { get; set; }
    [AllowedValues(true)] public bool Accepts { get; set; }
    [Required, MaxFileSize(10), FileTypes(".pdf", "text/*", "image/*", "application/zip")] public IFormFile? File { get; set; }
    [MaxLength(2), MaxFileSize(10), FileTypes(".pdf", "text/html")] public IReadOnlyList<IFormFile> Files { get; set; } = [];
    [Length(1, 2)] public List<int> Lines { get; set; } = [];
    [MinLength(1), MaxLength(1)] public IReadOnlyList<string> Words { get; set; } = [];

    [RegularExpression("[a-c]+")] public string Code { get; set; } = "";
    [OwnRule] public string Own { get; set; } = "";
    [OwnRequired] public string Inherited { get; set; } = "";
    [Range(1, 9)] public string Text { get; set; } = "";
    [Range(typeof(decimal), "1", "9")] public double Unlike { get; set; }
}

public static class RuledTexts
{
    public static string Missing => CultureInfo.CurrentUICulture.Name == "sv-SE" ? "{0} saknas." : "{0} is missing.";
    public static string Number => CultureInfo.CurrentUICulture.Name == "sv-SE" ? "Antal" : "Number";
}

public sealed class OwnRuleAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => false;
}

public sealed class OwnRequiredAttribute : RequiredAttribute;
