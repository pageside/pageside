using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace Pageside.CSharp;

/// <summary>
/// A form that the page sends to the server, with errors at the fields that they are about. Create one with
/// <see cref="Reactive.Form"/>, and spread what it has on your own elements.
/// </summary>
/// <remarks>The rest of it is in client/form.js, so the two must be changed together.</remarks>
/// <typeparam name="T">What the fields fill in, such as a record that a method on the server takes.</typeparam>
public sealed class Form<T> where T : notnull
{
    private readonly string _id;

    internal Form(string id, T value) => (_id, Value) = (id, value);

    /// <summary>
    /// What is in the fields now, and what the form began with in the rest. Give it another value to fill in the fields again.
    /// </summary>
    public T Value { get; set; }

    /// <summary>Whether it is on its way to the server. It can't be sent again until there is an answer.</summary>
    public bool IsSending => false;

    /// <summary>What went wrong, when it isn't about a field on the page. Otherwise it is empty.</summary>
    public string Message => "";

    /// <summary>For the element that shows <see cref="Message"/>. It is hidden when there is nothing to show.</summary>
    public Attributes Error => new() { ["role"] = "alert", ["hidden"] = true };

    /// <summary>For the <c>form</c> element.</summary>
    /// <param name="send">
    /// Runs with what is in the fields when the user sends the form. What the server says is wrong is shown at the fields, and
    /// other exceptions as <see cref="Message"/>.
    /// </param>
    // Without JavaScript nothing answers. Then post at least keeps what was written out of the address.
    public Attributes Element(Func<T, Task> send) => new() { ["id"] = _id, ["method"] = "post" };

    /// <summary>A field for a property, as in <c>form.Field(order => order.Customer)</c>.</summary>
    public Field<TField> Field<TField>(Expression<Func<T, TField>> property) =>
        property.Body is MemberExpression { Member: PropertyInfo member, Expression: ParameterExpression }
            ? new($"{_id}-{member.Name}", member.Name, (TField)member.GetValue(Value)!)
            : throw new ArgumentException("It must be a property, as in form.Field(order => order.Customer).", nameof(property));

    /// <summary>Fills in the fields with what the form began with, or was last given, and forgets the errors.</summary>
    public void Reset()
    {
    }
}

/// <summary>A field in a form, whatever is in it.</summary>
public abstract class Field
{
    private protected Field(string id, string name) => (Id, Name) = (id, name);

    private protected string Id { get; }

    private protected string Name { get; }

    /// <summary>Whether something must be filled in, since there is no value for an empty field.</summary>
    private protected bool IsRequired => Type.IsValueType && Nullable.GetUnderlyingType(Type) is null && Type != typeof(bool);

    /// <summary>What is wrong with it, or an empty string.</summary>
    public string Message => "";

    /// <summary>For the label.</summary>
    public Attributes Label => new() { ["for"] = Id };

    /// <summary>For the element that shows <see cref="Message"/>. It is hidden when there is nothing to show.</summary>
    public Attributes Error => new() { ["id"] = $"{Id}-error", ["hidden"] = true };

    /// <summary>
    /// For the <c>fieldset</c> around the radio buttons that <see cref="Field{T}.Radio"/> gives. Its <c>legend</c> is what the buttons
    /// have in common.
    /// </summary>
    public Attributes Group => new() { ["role"] = "radiogroup" };

    /// <summary>
    /// For the <c>input</c>, <c>select</c> or <c>textarea</c>. An input gets the type that fits, such as a date. Attributes that
    /// you write yourself on the element count before these.
    /// </summary>
    public Attributes Input
    {
        get
        {
            var type = Nullable.GetUnderlyingType(Type) ?? Type;
            var isFlag = Type == typeof(bool);
            var isNumber = !type.IsEnum && System.Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal;
            return new()
            {
                ["type"] = isFlag ? "checkbox"
                    : isNumber ? "number"
                    : type == typeof(DateOnly) ? "date"
                    : type == typeof(TimeOnly) ? "time"
                    : type == typeof(DateTime) ? "datetime-local"
                    : null,
                // Otherwise the browser only takes whole numbers, and whole minutes from the time that is there.
                ["step"] = type == typeof(decimal) || type == typeof(double) || type == typeof(float)
                    || type == typeof(TimeOnly) || type == typeof(DateTime) ? "any" : null,
                ["required"] = IsRequired,
                ["id"] = Id,
                ["name"] = Name,
                [isFlag ? "checked" : "value"] = isFlag ? Content : Text(Content),
            };
        }
    }

    private protected abstract Type Type { get; }

    private protected abstract object? Content { get; }

    /// <summary>A value as fields have it, which is the same in all languages.</summary>
    private protected static string Text(object? value) => value switch
    {
        bool isTrue => isTrue ? "true" : "false",
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => WithoutSeconds(time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
        DateTime time => WithoutSeconds(time.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)),
        IFormattable other => other.ToString(null, CultureInfo.InvariantCulture),
        _ => value?.ToString() ?? "",
    };

    private static string WithoutSeconds(string time) => time.EndsWith(":00") ? time[..^3] : time;
}

/// <summary>A field in a form.</summary>
/// <typeparam name="T">What is in it. Use one that can be null, such as <c>decimal?</c>, for a field that begins empty.</typeparam>
public sealed class Field<T> : Field
{
    internal Field(string id, string name, T value) : base(id, name) => Value = value;

    /// <summary>What is in it now. While it can't be read, such as an empty field for a number, it is the default value.</summary>
    public T Value { get; set; }

    /// <summary>
    /// A radio button that gives the field a value, for a field that is a few of them instead of one <c>input</c>. Put
    /// <see cref="Field.Group"/> on the element around them.
    /// </summary>
    /// <param name="value">What is in the field when this one is chosen.</param>
    public RadioButton Radio(T value) => new(Id, Name, Text(value), EqualityComparer<T>.Default.Equals(value, Value), IsRequired);

    private protected override Type Type => typeof(T);

    private protected override object? Content => Value;
}

/// <summary>One of the radio buttons for a field.</summary>
public sealed class RadioButton
{
    private readonly string _id;

    internal RadioButton(string field, string name, string value, bool isChosen, bool isRequired)
    {
        // An id can't have a space in it.
        _id = $"{field}-{value.Replace("%", "%25").Replace(" ", "%20")}";
        Input = new()
        {
            ["type"] = "radio", ["required"] = isRequired, ["id"] = _id, ["name"] = name, ["value"] = value, ["checked"] = isChosen,
        };
    }

    /// <summary>For the <c>input</c>.</summary>
    public Attributes Input { get; }

    /// <summary>For the label.</summary>
    public Attributes Label => new() { ["for"] = _id };
}
