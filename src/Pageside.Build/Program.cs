using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.ClearScript.V8;

namespace Pageside.Build;

/// <summary>What <c>dotnet publish</c> starts, by Pageside.Build.targets. The errors are written so that MSBuild knows them.</summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["publish", var app, var output, var packages]:
                    FindV8(packages);
                    await PublishAsync(app, output);
                    return 0;

                // For Pageside's own files, which aren't an app.
                case ["types", var folder, .. var projects]:
                    await new PackageInstaller(Path.GetFullPath(folder)).InstallAsync();
                    foreach (var project in projects)
                    {
                        ThrowOnErrors(await TypeCheck.RunAsync(Path.GetFullPath(folder), ["-p", project]));
                    }

                    return 0;

                default:
                    throw new ClientBuildException("Use 'dotnet publish' to build the pages.");
            }
        }
        catch (ClientBuildException e)
        {
            Console.WriteLine(e.ForMSBuild);
            return 1;
        }
        catch (Exception e)
        {
            // Such as a disk that is full. MSBuild shows the first line, and the rest tells where it was.
            Console.WriteLine($"Pageside : error : {e}");
            return 1;
        }
    }

    private static async Task PublishAsync(string app, string output)
    {
        var clock = Stopwatch.StartNew();
        // It is never disposed. .NET can crash if it stops at the same time as V8 does, and esbuild stops by itself.
        var builder = new ClientBuilder(app, isDevelopment: false);
        var build = await builder.BuildAsync();
        var audit = Audit.RunAsync(app);
        ThrowOnErrors(await TypeCheck.RunAsync(app));
        build.Save(output);
        Console.WriteLine($"  The pages were built in {clock.ElapsedMilliseconds} ms.");

        var (vulnerabilities, errors) = await audit;
        foreach (var line in vulnerabilities.Select(v => v.ForMSBuild).Concat(errors.Select(e => $"  {e}")))
        {
            Console.WriteLine(line);
        }
    }

    private static void ThrowOnErrors(string types)
    {
        if (types != "")
        {
            // TypeScript writes its errors in the same way as MSBuild.
            throw new ClientBuildException(types) { ForMSBuild = types };
        }
    }

    /// <summary>
    /// The app can be published for another kind of computer than this one, so V8 is not taken from what is published. NuGet has
    /// it for all kinds of computers.
    /// </summary>
    private static void FindV8(string packages)
    {
        var system = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        var name = $"{system}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";
        var assembly = typeof(V8ScriptEngine).Assembly;
        string FolderOf(string package) => Path.Combine(packages, $"microsoft.clearscript.v8.{package}", assembly.GetName().Version!.ToString());
        NativeLibrary.SetDllImportResolver(assembly, (library, _, _) =>
            NativeLibrary.TryLoad(Path.Combine(FolderOf($"native.{name}"), "runtimes", name, "native", library), out var v8) ? v8 : 0);

        // What V8 knows about languages takes 10 MB, so it isn't in Pageside's package either.
        AssemblyLoadContext.Default.Resolving += (context, missing) => missing.Name == "ClearScript.V8.ICUData"
            ? context.LoadFromAssemblyPath(Directory.GetFiles(FolderOf("icudata"), $"{missing.Name}.dll", SearchOption.AllDirectories)[0])
            : null;
    }
}
