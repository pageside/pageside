using Pageside.Compiler;

namespace Pageside.Build;

/// <summary>
/// Divides the JavaScript that pages in C# share into what it declares, so that an app can leave out what its pages don't use.
/// Pageside.CSharp puts together what an app needs, see ScriptParts.cs there.
/// </summary>
internal static class ScriptParts
{
    /// <summary>
    /// Minifies a module, and returns a line for each declaration in it, in the order that they have. It has the name, the names of the
    /// others that the code uses with a space between, and the code. There is a tab between them.
    /// </summary>
    /// <param name="module">Has nothing but declarations outside of the functions.</param>
    public static string Divide(string module)
    {
        try
        {
            return string.Join('\n', Minifier.Divide(module).Select(d => !d.Code.Contains('\n') ? $"{d.Name}\t{string.Join(' ', d.Uses)}\t{d.Code}"
                : throw new ClientBuildException($"This can't be a part of its own, since a text in it has several lines: {d.Code}")));
        }
        catch (SyntaxException e)
        {
            throw new ClientBuildException(e.Message);
        }
    }
}
