using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Pageside.CSharp;

/// <summary>
/// Tells the browser the rules of the fields on a page, so that client/form.js can check them before anything is sent. The texts are
/// those that the server would answer with. The server checks everything anyway, so a rule that can't be exactly the same in
/// JavaScript is left to it, and so are all that the app has made itself.
/// </summary>
internal static class FieldRules
{
    /// <summary>
    /// Writes a list of rules for each field. A rule is a list too, with its name in client/form.js, its text and its limits.
    /// </summary>
    /// <param name="json">Where to write.</param>
    /// <param name="fields">The properties, and the types that they are in.</param>
    public static void Write(Utf8JsonWriter json, IReadOnlyList<(Type? Type, string Property)> fields)
    {
        json.WriteStartArray();
        foreach (var (type, property) in fields)
        {
            json.WriteStartArray();
            foreach (var (name, text, limits) in Of(type, property))
            {
                json.WriteStartArray();
                json.WriteStringValue(name);
                json.WriteStringValue(text);
                foreach (var limit in limits)
                {
                    JsonSerializer.Serialize(json, limit);
                }

                json.WriteEndArray();
            }

            json.WriteEndArray();
        }

        json.WriteEndArray();
    }

    private static IEnumerable<(string Name, string Text, object?[] Limits)> Of(Type? owner, string name)
    {
        if (owner?.GetProperties().FirstOrDefault(p => p.Name == name) is not { } property)
        {
            yield break;
        }

        var parameter = owner.GetConstructors().SelectMany(c => c.GetParameters())
            .FirstOrDefault(p => p.Name == name && p.ParameterType == property.PropertyType);
        var (title, rules) = CallValidation.RulesOf(property, parameter);
        // As on the server, there is nothing more to say about one that is missing.
        foreach (var rule in rules.OrderByDescending(r => r is RequiredAttribute))
        {
            // One that inherits a rule in .NET can do something else than that.
            if (rule is not (MaxFileSizeAttribute or FileTypesAttribute) && rule.GetType().Assembly != typeof(RequiredAttribute).Assembly)
            {
                continue;
            }

            var text = rule is CompareAttribute compare ? TextOf(compare, title, owner) : rule.FormatErrorMessage(title);
            if (text is not null && InBrowser(rule, property.PropertyType, owner) is var (kind, limits))
            {
                yield return (kind, text, limits);
            }
        }
    }

    /// <summary>What the rule is called in client/form.js, and its limits. It is null for one that only the server checks.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="type">The type of the property.</param>
    /// <param name="owner">What the property is in.</param>
    private static (string Name, object?[] Limits)? InBrowser(ValidationAttribute rule, Type type, Type owner)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        var isText = type == typeof(string);
        var isList = !isText && typeof(IEnumerable).IsAssignableFrom(type);
        var isFile = type == typeof(IFormFile);
        return rule switch
        {
            RequiredAttribute required => ("required", [required.AllowEmptyStrings]),
            StringLengthAttribute length when isText => ("length", [length.MinimumLength, length.MaximumLength]),
            MinLengthAttribute length when isText || isList => ("length", [length.Length, null]),
            MaxLengthAttribute length when isText || isList => ("length", [0, length.Length < 0 ? null : length.Length]),
            LengthAttribute length when isText || isList => ("length", [length.MinimumLength, length.MaximumLength]),
            EmailAddressAttribute when isText => ("email", []),
            RangeAttribute range => Range(range, type),
            AllowedValuesAttribute allowed when !isList && !isFile => ("allowed", [Texts(allowed.Values, type)]),
            DeniedValuesAttribute denied when !isList && !isFile => ("denied", [Texts(denied.Values, type)]),
            // Two decimals can be the same amount and still not be the same in JavaScript.
            CompareAttribute compare when owner.GetProperty(compare.OtherProperty)?.PropertyType == type && type != typeof(decimal) && !isList && !isFile =>
                ("same", [compare.OtherProperty]),
            MaxFileSizeAttribute size when isFile || typeof(IEnumerable<IFormFile>).IsAssignableFrom(type) => ("size", [size.Bytes]),
            FileTypesAttribute types when isFile || typeof(IEnumerable<IFormFile>).IsAssignableFrom(type) => ("types", [types.Types]),
            _ => null,
        };
    }

    /// <summary>The limits as numbers, which is what all types that have an order are in the browser, and whether the limits are outside.</summary>
    private static (string Name, object?[] Limits)? Range(RangeAttribute range, Type type)
    {
        var isNumber = type.IsEnum || Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal;
        if (range.OperandType != type ? !isNumber || (range.OperandType != typeof(int) && range.OperandType != typeof(double))
            : !isNumber && type != typeof(DateOnly) && type != typeof(TimeOnly) && type != typeof(DateTime) && type != typeof(bool))
        {
            return null;
        }

        // They are texts until the rule is used, which it was for its message.
        var (least, most) = (Number(range.Minimum), Number(range.Maximum));
        var (isAbove, isBelow) = (range.MinimumIsExclusive, range.MaximumIsExclusive);
        if (range.OperandType == typeof(int) && (type == typeof(decimal) || type == typeof(double) || type == typeof(float)))
        {
            // .NET makes an int of the value first. So 9.5 is too much for [Range(1, 9)], since it becomes 10, but 9.4 isn't. What is in
            // the middle becomes an even number.
            (least, most) = (least + (isAbove ? 1 : 0), most - (isBelow ? 1 : 0));
            (isAbove, isBelow) = (least % 2 != 0, most % 2 != 0);
            (least, most) = (least - 0.5, most + 0.5);
        }

        return ("range", [Finite(least), Finite(most), isAbove, isBelow]);

        static double Number(object limit) => limit switch
        {
            DateOnly date => date.DayNumber,
            TimeOnly time => time.Ticks,
            DateTime time => time.Ticks,
            _ => Convert.ToDouble(limit, CultureInfo.InvariantCulture),
        };

        // JSON has no infinity, and then there is no limit.
        static double? Finite(double limit) => double.IsFinite(limit) ? limit : null;
    }

    /// <summary>Values as they are written in a field. One of another type than the property is never the same as what is in that.</summary>
    private static string?[] Texts(object?[] values, Type type) =>
        [.. values.Where(v => v is null || v.GetType() == type).Select(v => v is null ? null : Field.Text(v))];

    /// <summary>
    /// The text of a rule that compares two properties. Only the rule itself knows what the other one is called in it, and it looks that up
    /// when the two are different.
    /// </summary>
    private static string? TextOf(CompareAttribute rule, string title, Type owner) =>
        owner.IsAbstract || owner.GetProperty(rule.OtherProperty)?.CanWrite != true ? null
            : rule.GetValidationResult(new object(), new(RuntimeHelpers.GetUninitializedObject(owner), title, null, null))?.ErrorMessage;
}
