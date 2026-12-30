namespace Pageside.CSharp;

/// <summary>
/// JavaScript that has been divided into what it declares, so that what an app doesn't use can be left out. Pageside.Build divides it
/// when Pageside is built, and describes the format in a file with the same name.
/// </summary>
internal sealed class ScriptParts
{
    private readonly Part[] _parts;

    public ScriptParts(string text) => _parts = Array.ConvertAll(text.Split('\n'), line =>
    {
        var part = line.Split('\t', 3);
        return new Part(part[0], part[1].Split(' ', StringSplitOptions.RemoveEmptyEntries), part[2]);
    });

    /// <summary>Returns the JavaScript with these names, and with what they use in their turn.</summary>
    public string Only(IEnumerable<string> names)
    {
        var parts = _parts.ToDictionary(p => p.Name);
        var kept = new HashSet<string>();
        var left = new Stack<string>(names);
        while (left.TryPop(out var name))
        {
            if (parts.TryGetValue(name, out var part) && kept.Add(name))
            {
                Array.ForEach(part.Uses, left.Push);
            }
        }

        // In the same order as before, since a constant has to come before what uses it.
        return string.Join('\n', _parts.Where(p => kept.Contains(p.Name)).Select(p => p.Code));
    }

    /// <summary>The names that scripts use of a module.</summary>
    /// <param name="module">What the module is called in the scripts.</param>
    /// <param name="scripts">The code that uses it, which always writes <c>module.name</c>.</param>
    public static HashSet<string> UsedOf(string module, IEnumerable<string> scripts)
    {
        var names = new HashSet<string>();
        var use = $"{module}.";
        foreach (var script in scripts)
        {
            for (var i = script.IndexOf(use, StringComparison.Ordinal); i >= 0; i = script.IndexOf(use, i + 1, StringComparison.Ordinal))
            {
                var start = i + use.Length;
                var end = start;
                while (end < script.Length && IsInName(script[end]))
                {
                    end++;
                }

                // It can be the end of another name.
                if (i == 0 || !IsInName(script[i - 1]))
                {
                    names.Add(script[start..end]);
                }
            }
        }

        return names;

        static bool IsInName(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '$';
    }

    // A class and not a tuple, since .NET has code that is ready for lists of classes. That makes the app start faster.
    private sealed class Part(string name, string[] uses, string code)
    {
        public string Name => name;

        public string[] Uses => uses;

        public string Code => code;
    }
}
