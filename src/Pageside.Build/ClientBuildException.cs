using Pageside.Compiler;

namespace Pageside.Build;

/// <summary>The pages could not be built. The message is for the one who writes them.</summary>
internal sealed class ClientBuildException(string message) : Exception(message)
{
    /// <summary>The same as MSBuild wants it, with the file and the place first on each line.</summary>
    public string ForMSBuild { get; init; } = $"Pageside : error : {message}";

    /// <summary>What is wrong in the files, if that is what it is.</summary>
    public IReadOnlyList<BundleError> Errors { get; init; } = [];
}
