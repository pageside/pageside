using Pageside.Build;

const string help = """
    Adds and removes npm packages in the app in this folder.

      dotnet pageside add <package> ...       Adds packages, or changes their versions
      dotnet pageside remove <package> ...    Removes packages

    A package can have a version, such as date-fns@4.4.0, date-fns@^4 or date-fns@next. Otherwise it is the latest one.

      --dev    Adds the packages under devDependencies, such as types for TypeScript
    """;

var isForDevelopment = args.Any(a => a is "--dev" or "-D");
string[] words = [.. args.Where(a => a is not ("--dev" or "-D"))];
if (words is [] or ["--help" or "-h" or "help"])
{
    Console.WriteLine(help);
    return 0;
}

var folder = Directory.GetCurrentDirectory();
var packages = new AppPackages(folder);
try
{
    switch (words)
    {
        case ["add", _, ..] when !words.Any(w => w.StartsWith('-')):
            foreach (var (name, version) in await packages.AddAsync(words[1..], isForDevelopment))
            {
                Console.WriteLine($"Added {name} {version}.");
            }

            var (vulnerabilities, errors) = await Audit.RunAsync(folder);
            foreach (var line in vulnerabilities.Select(v => $"Warning: {v}").Concat(errors))
            {
                Console.WriteLine(line);
            }

            return 0;

        case ["remove", _, ..] when !isForDevelopment && !words.Any(w => w.StartsWith('-')):
            await packages.RemoveAsync(words[1..]);
            Console.WriteLine($"Removed {string.Join(", ", words[1..])}.");
            return 0;

        default:
            Console.Error.WriteLine($"'{string.Join(' ', args)}' is not something that Pageside can do.\n\n{help}");
            return 1;
    }
}
catch (ClientBuildException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
