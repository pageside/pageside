using Microsoft.ClearScript.V8;

namespace Pageside.Build;

/// <summary>Starts programs that are made for Node or browsers in V8 instead.</summary>
internal static class JavaScript
{
    /// <param name="esbuild">Makes one file of the program and the packages that it uses.</param>
    /// <param name="name">Name of the program, which is in the folder tools.</param>
    /// <param name="folder">Where node_modules is.</param>
    /// <param name="version">Which version the packages have, if it can change.</param>
    public static async Task<V8ScriptEngine> StartAsync(Esbuild esbuild, string name, string folder, string version = "")
    {
        string[] sources = [$"{name}.js", "assert.js", "path.js"];
        var modules = Path.Combine(folder, "node_modules", ".pageside", $"{name}-{version}{Resources.Hash([.. sources.Select(s => $"tools/{s}")])}");
        var bundle = Path.Combine(modules, "bundle.js");
        if (!File.Exists(bundle))
        {
            foreach (var source in sources)
            {
                Files.Update(Path.Combine(modules, source), Resources.Read($"tools/{source}"));
            }

            var result = await esbuild.BuildAsync(
                modules,
                [("bundle", $"./{name}.js")],
                [
                    "--minify", "--format=iife", "--platform=browser", "--alias:assert=./assert.js", "--alias:path=./path.js",
                    // Babel only uses it for shorter names of the hooks, and emitFullSignatures turns that off.
                    "--external:crypto",
                    "--define:process.env.NODE_ENV=\"production\"", "--define:global=globalThis",
                ],
                []);
            Files.Write(bundle, result.Files["bundle.js"]);
        }

        // What takes time in C#, such as reading a file, is a promise in JavaScript.
        var engine = new V8ScriptEngine(V8ScriptEngineFlags.EnableTaskPromiseConversion);
        engine.Execute("v8.js", Resources.Read("tools/v8.js"));
        engine.Execute($"{name}.js", await File.ReadAllTextAsync(bundle));
        return engine;
    }
}
