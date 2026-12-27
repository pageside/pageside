namespace Pageside.Build;

/// <summary>The pages could not be built. The message is for the one who writes them.</summary>
internal sealed class ClientBuildException(string message) : Exception(message)
{
    /// <summary>The same as MSBuild wants it, with the file and the place first on each line.</summary>
    public string ForMSBuild { get; init; } = $"Pageside : error : {message}";
}

/// <summary>There is something wrong in one of the app's files.</summary>
/// <param name="message">What is wrong.</param>
/// <param name="file">The path to the file.</param>
/// <param name="line">Where in the file, from 1.</param>
/// <param name="column">Where on the line, from 0.</param>
internal sealed class SourceException(string message, string file, int line, int column) : Exception(message)
{
    public string File => file;
    public int Line => line;
    public int Column => column;
}
