using System.Diagnostics;
using Pageside.Compiler;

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
                case ["publish", var app, var output]:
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

                // For the JavaScript in Pageside's packages. The first files stay whole, and the others are divided.
                case ["minify", var output, var whole, var divided]:
                    Directory.CreateDirectory(output);
                    foreach (var file in whole.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        File.WriteAllText(Path.Combine(output, Path.GetFileName(file)), Minifier.Minify(File.ReadAllText(file)));
                    }

                    foreach (var file in divided.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        File.WriteAllText(Path.Combine(output, Path.GetFileNameWithoutExtension(file) + ".parts"), ScriptParts.Divide(File.ReadAllText(file)));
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
}
