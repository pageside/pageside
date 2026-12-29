using System.Diagnostics;

namespace Pageside.Build;

/// <summary>Finds errors in the types, which the compiler doesn't look at.</summary>
internal static class TypeCheck
{
    /// <param name="folder">The folder with tsconfig.json. Without that file nothing is checked.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <returns>One error on each line, or nothing.</returns>
    public static async Task<string> RunAsync(string folder, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(Path.Combine(folder, "tsconfig.json")))
        {
            return "";
        }

        return await RunAsync(folder, ["--noEmit"], cancellationToken);
    }

    /// <param name="folder">Where tsc starts.</param>
    /// <param name="arguments">What to tell it.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <returns>One error on each line, or nothing.</returns>
    public static async Task<string> RunAsync(string folder, string[] arguments, CancellationToken cancellationToken = default)
    {
        var tools = await Tools.GetAsync();
        using var process = Process.Start(new ProcessStartInfo(tools.TypeScript, [.. arguments, "--pretty", "false"])
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
        })!;
        try
        {
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return process.ExitCode == 0 ? "" : output.Trim() is { Length: > 0 } errors ? errors : $"tsc stopped with exit code {process.ExitCode}.";
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            // It has files open until it has ended, and on Windows they can't be removed before that.
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
    }
}
