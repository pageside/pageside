namespace Pageside.CSharp;

/// <summary>State that can be changed. What reads <see cref="Value"/> in a view is updated when it changes.</summary>
public sealed class Signal<T>
{
    internal Signal(T value) => Value = value;

    /// <summary>The current value.</summary>
    public T Value { get; set; }
}

/// <summary>A value that is computed from signals, and only again when one of them has changed.</summary>
public sealed class Memo<T>
{
    internal Memo(T value) => Value = value;

    /// <summary>The current value.</summary>
    public T Value { get; }
}

/// <summary>Functions for values that change. Meant for <c>using static</c>. The server renders once, so there nothing reacts.</summary>
public static class Reactive
{
    /// <summary>Creates state with a first value.</summary>
    public static Signal<T> Signal<T>(T value) => new(value);

    /// <summary>Creates a computed value.</summary>
    public static Memo<T> Memo<T>(Func<T> compute) => new(compute());

    /// <summary>Runs in the browser when the view is in place, and again when a signal that it read has changed.</summary>
    public static void Effect(Action run) { }

    /// <summary>
    /// The same for something that waits, such as a search on the server. The token is canceled when it runs again or the view
    /// is removed, so pass it on to what you wait for. Only signals that are read before the first <c>await</c> count.
    /// </summary>
    public static void Effect(Func<CancellationToken, Task> run) { }

    /// <summary>Runs when the view is removed, or before the surrounding effect runs again.</summary>
    public static void OnCleanup(Action cleanup) { }

    /// <summary>Creates a form that the page sends to the server.</summary>
    /// <param name="value">What the fields begin with.</param>
    /// <param name="failure">What the user is told when it can't be sent, such as when the server doesn't answer.</param>
    [JavaScript("form.create($.uniqueId(), value, failure, $)")]
    public static Form<T> Form<T>(T value, string failure) where T : notnull => new(Markup.UniqueId(), value);

    /// <summary>Makes several changes and updates the view once.</summary>
    public static void Batch(Action change) => change();
}
