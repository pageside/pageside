namespace Pageside.Build;

/// <summary>The pages could not be built. The message is for the one who writes them.</summary>
internal sealed class ClientBuildException(string message) : Exception(message)
{
    /// <summary>The same as MSBuild wants it, with the file and the place first on each line.</summary>
    public string ForMSBuild { get; init; } = $"Pageside : error : {message}";

    /// <summary>The files that have something wrong, if that is known. Their names are from the folder of the app.</summary>
    public IReadOnlyCollection<string> Files { get; init; } = [];

    /// <summary>The package or the file that can't be found, if that is what is wrong.</summary>
    public string? Missing { get; init; }
}
