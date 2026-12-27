using System.Runtime.InteropServices;

namespace Pageside.Build;

/// <summary>This computer, with the names that npm packages have.</summary>
internal static class Platform
{
    public static string System { get; } = OperatingSystem.IsWindows() ? "win32" : OperatingSystem.IsMacOS() ? "darwin" : "linux";

    public static string Processor { get; } = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
}
