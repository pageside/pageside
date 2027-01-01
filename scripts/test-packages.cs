// Tests the packages in artifacts instead of the code in src: dotnet run scripts/test-packages.cs
// First the browser tests, then that a sample app can be published and started, also with pages in both C# and React, and last the
// command that adds packages from npm.
// Arguments go to dotnet test.
using System.Diagnostics;
using System.Net;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

var repo = Path.GetFullPath(Path.Combine(Folder(), ".."));
var packages = Path.Combine(repo, "artifacts");
var version = Directory.Exists(packages)
    ? Directory.GetFiles(packages, "Pageside.JavaScript.*.nupkg").OrderByDescending(File.GetLastWriteTimeUtc).Select(f => Path.GetFileNameWithoutExtension(f)["Pageside.JavaScript.".Length..]).FirstOrDefault()
    : null;
if (version is null)
{
    throw new InvalidOperationException("There are no packages. Make them with: dotnet pack --output artifacts -p:Version=0.3.0-preview.1");
}

// Outside the repo, so that nothing is found there by mistake.
var folder = Directory.CreateTempSubdirectory("pageside-").FullName;
try
{
    foreach (var path in (string[])["samples", "tests/Browser.Tests", "tests/Csjsx.App", "Directory.Build.props", "Directory.Packages.props", "global.json"])
    {
        Copy(Path.Combine(repo, path), Path.Combine(folder, path));
    }

    foreach (var file in Directory.GetFiles(folder, "*.csproj", SearchOption.AllDirectories))
    {
        var project = File.ReadAllText(file);
        project = Regex.Replace(project, """<ProjectReference Include="[.\\]+src\\[^"]+\\([^"\\]+)\.csproj" />""", $"""<PackageReference Include="$1" VersionOverride="{version}" />""");
        // The packages bring these with them.
        project = Regex.Replace(project, """<Import Project="[^"]+\\Pageside\.Build\.targets" />""", "");
        project = Regex.Replace(project, """<Import Project="[^"]+\\Pageside\.CSharp\.props" />""",
            $"""<ItemGroup><PackageReference Include="Pageside.CSharp" VersionOverride="{version}" /></ItemGroup>""");
        project = Regex.Replace(project, """<Import Project="[^"]+\\Pageside\.Headless\.targets" />""",
            $"""<ItemGroup><PackageReference Include="Pageside.Headless" VersionOverride="{version}" /></ItemGroup>""");
        File.WriteAllText(file, project);
    }

    File.WriteAllText(Path.Combine(folder, "nuget.config"), $"""
        <configuration><packageSources>
          <clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /><add key="artifacts" value="{packages}" />
        </packageSources></configuration>
        """);

    Run(["build", "tests/Browser.Tests"]);
    Run(["test", "--project", "tests/Browser.Tests", "--no-build", .. args]);

    // For another kind of computer than this one, since many publish from Windows to Linux. Visual Studio leaves the property empty.
    Run([
        "publish", "samples/Orders.React", "--runtime", OperatingSystem.IsWindows() ? "linux-x64" : "win-x64", "--output", "published/other",
        "-p:DOTNET_HOST_PATH=", "-p:PublishReadyToRun=true",
    ]);
    Expect(Directory.GetFiles(Path.Combine(folder, "published/other/pageside/client"), "Orders.Index-*.js").Length == 1, "The pages are missing in the published app.");
    ExpectMachineCode("published/other");

    Run(["publish", "samples/Orders.React", "--output", "published/Orders.React"]);
    await Visit("Orders.React");

    // A page can be in C# when the others are in React. One of them has the components, which then are in both.
    foreach (var page in (string[])["Orders/Details", "Components/Index"])
    {
        File.Delete(Path.Combine(folder, $"samples/Orders.React/Pages/{page}.tsx"));
        File.Copy(Path.Combine(folder, $"samples/Orders.CSharp/Pages/{page}.csjsx"), Path.Combine(folder, $"samples/Orders.React/Pages/{page}.csjsx"));
    }

    Run(["add", "samples/Orders.React", "package", "Pageside.CSharp", "--version", version]);
    Run(["publish", "samples/Orders.React", "--output", "published/both", "-p:PublishReadyToRun=true"]);
    ExpectMachineCode("published/both");
    await Visit("Orders.React", "both");

    Run(["new", "tool-manifest"]);
    Run(["tool", "install", "Pageside.Tool", "--version", version]);
    Run(["pageside", "add", "date-fns"], "samples/Orders.React");
    Expect(File.Exists(Path.Combine(folder, "samples/Orders.React/node_modules/date-fns/package.json")), "dotnet pageside add didn't install the package.");
    Run(["pageside", "remove", "date-fns"], "samples/Orders.React");
    Expect(!Directory.Exists(Path.Combine(folder, "samples/Orders.React/node_modules/date-fns")), "dotnet pageside remove didn't take away the package.");

    Console.WriteLine($"The packages work, version {version}.");
}
finally
{
    try
    {
        Directory.Delete(folder, recursive: true);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
        // Windows doesn't remove files that MSBuild still has open. What the tests found is more important.
        Console.WriteLine($"'{folder}' is still there. {e.Message}");
    }
}

async Task Visit(string sample, string? output = null)
{
    const string address = "http://127.0.0.1:5099";
    using var app = Process.Start(Dotnet([$"{sample}.dll", "--urls", address], $"published/{output ?? sample}"))!;
    try
    {
        using var client = new HttpClient { BaseAddress = new(address) };
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var html = await client.GetStringAsync("/orders");
                Expect(html.Contains("Åkessons Bageri"), "The page is not what it should be.");
                Expect((await client.GetStringAsync("/orders/3")).Contains("<dd>Norrlands Trä</dd>"), "The page with one order is not what it should be.");
                Expect((await client.GetStringAsync("/components")).Contains("role=\"menu\""), "The page with the components is not what it should be.");
                Expect(!html.Contains("changes.js"), "The page has what is only for development.");
                foreach (Match file in Regex.Matches(html, "(?:href|src)=\"(/pageside/[^\"]+)\""))
                {
                    using var response = await client.GetAsync(file.Groups[1].Value);
                    Expect(response.StatusCode == HttpStatusCode.OK, $"{file.Groups[1].Value} is missing.");
                }

                return;
            }
            catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConnectionError && attempt < 50)
            {
                await Task.Delay(200);
            }
        }
    }
    finally
    {
        app.Kill();
        await app.WaitForExitAsync();
    }
}

// .NET makes it of the script for the server too, and not only of the app.
void ExpectMachineCode(string app)
{
    using var code = new PEReader(File.OpenRead(Directory.GetFiles(Path.Combine(folder, app, "pageside"), "server.*.dll").Single()));
    Expect(code.PEHeaders.CorHeader!.ManagedNativeHeaderDirectory.Size > 0, $"The script in {app} has no machine code.");
}

void Run(string[] arguments, string directory = "")
{
    using var process = Process.Start(Dotnet(arguments, directory))!;
    process.WaitForExit();
    Expect(process.ExitCode == 0, $"dotnet {string.Join(' ', arguments)} stopped with exit code {process.ExitCode}.");
}

ProcessStartInfo Dotnet(string[] arguments, string directory) => new("dotnet", arguments)
{
    WorkingDirectory = Path.Combine(folder, directory),
    // A folder of its own, since NuGet never looks again for a version that it already has.
    Environment = { ["NUGET_PACKAGES"] = Path.Combine(folder, "packages") },
};

static void Expect(bool isTrue, string message)
{
    if (!isTrue)
    {
        throw new InvalidOperationException(message);
    }
}

static void Copy(string from, string to)
{
    if (File.Exists(from))
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to);
        return;
    }

    foreach (var path in Directory.GetFileSystemEntries(from).Where(p => Path.GetFileName(p) is not ("bin" or "obj" or "node_modules")))
    {
        Copy(path, Path.Combine(to, Path.GetFileName(path)));
    }
}

static string Folder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
