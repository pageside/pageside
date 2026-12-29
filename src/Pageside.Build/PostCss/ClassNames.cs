namespace Pageside.Build;

/// <summary>
/// Finds everything in a file that can be a class in Tailwind, whatever language the file is in. It finds the same as Tailwind's own
/// search, and rather too much than too little, since Tailwind leaves out what isn't a class.
/// </summary>
internal static class ClassNames
{
    private const string Quotes = "\"'`";

    public static void AddTo(HashSet<string> names, ReadOnlySpan<char> text)
    {
        var lookup = names.GetAlternateLookup<ReadOnlySpan<char>>();
        for (var start = 0; start < text.Length; start++)
        {
            if (start > 0 && !IsEdge(text[start - 1]) && text[start - 1] is not ('.' or '>' or '(' or ','))
            {
                continue;
            }

            var end = End(text, start);
            if (end > start && (end == text.Length || IsEdge(text[end]) || text[end] is '<' or '=' or ':' or ']' or '\\' or ','))
            {
                lookup.Add(text[start..end]);
            }
        }
    }

    private static bool IsEdge(char letter) => char.IsWhiteSpace(letter) || letter is '{' or '}' || Quotes.Contains(letter);

    /// <summary>Where something that starts here has to end, or the start if it can't be a class.</summary>
    private static int End(ReadOnlySpan<char> text, int start)
    {
        if (!char.IsAsciiLetterOrDigit(text[start]) && text[start] is not ('-' or '_' or '@' or '!' or '*' or '['))
        {
            return start;
        }

        var i = start;
        while (i < text.Length)
        {
            var letter = text[i];
            if (letter is '[' or '(')
            {
                i = EndOfGroup(text, i);
                if (i < 0)
                {
                    return start;
                }
            }
            else if (char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_' or ':' or '/' or '%' or '!' or '@' or '*'
                // As in p-1.5.
                || letter == '.' && i > start && char.IsAsciiDigit(text[i - 1]) && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))
            {
                i++;
            }
            else
            {
                break;
            }
        }

        // { flex: isOpen } in clsx.
        return i > start && text[i - 1] == ':' ? i - 1 : i;
    }

    /// <summary>Goes past [&amp;>svg], or content-['a]b'], where quotes can have anything but spaces in them.</summary>
    private static int EndOfGroup(ReadOnlySpan<char> text, int start)
    {
        Span<char> open = stackalloc char[16];
        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            var letter = text[i];
            var inside = depth > 0 ? open[depth - 1] : '\0';
            if (char.IsWhiteSpace(letter))
            {
                return -1;
            }

            if (letter == '\\')
            {
                i++;
            }
            else if (Quotes.Contains(inside))
            {
                if (letter == inside)
                {
                    depth--;
                }
            }
            else if (letter is '[' or '(' or '{' || Quotes.Contains(letter))
            {
                if (depth == open.Length)
                {
                    return -1;
                }

                open[depth++] = letter switch { '[' => ']', '(' => ')', '{' => '}', _ => letter };
            }
            else if (letter == inside)
            {
                if (--depth == 0)
                {
                    return i + 1;
                }
            }
            else if (letter is ']' or ')' or '}')
            {
                return -1;
            }
        }

        return -1;
    }
}
