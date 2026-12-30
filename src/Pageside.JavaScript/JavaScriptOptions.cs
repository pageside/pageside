namespace Pageside;

/// <summary>Settings for <see cref="JavaScriptExtensions.AddPagesideJavaScript"/>.</summary>
public sealed class JavaScriptOptions
{
    /// <summary>
    /// How many pages can render at the same time. Each renderer is a JavaScript engine with its own copy of the app.
    /// A published app creates one when it starts, and the others the first time that they are needed.
    /// </summary>
    public int MaxRenderers { get; set; } = Environment.ProcessorCount;

    /// <summary>How long one page may render before it is stopped.</summary>
    public TimeSpan RenderTimeout { get; set; } = TimeSpan.FromSeconds(5);
}
