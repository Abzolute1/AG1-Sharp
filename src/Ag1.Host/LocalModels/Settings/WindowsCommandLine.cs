using System.Text;

namespace Ag1.Host.LocalModels.Settings;

/// <summary>
/// Arguments to and from one Windows command line, by the rules the C runtime and <c>CommandLineToArgvW</c> read them with: an argument
/// with a space, a tab or a quote is quoted; backslashes are doubled only before a quote; a quote inside is escaped with a backslash.
/// </summary>
internal static class WindowsCommandLine
{
    /// <summary>The arguments as one command line.</summary>
    public static string Join(IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return string.Join(' ', arguments.Select(Quote));
    }

    /// <summary>One argument, quoted when it must be.</summary>
    public static string Quote(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
        {
            return argument;
        }

        var quoted = new StringBuilder("\"");
        int backslashes = 0;
        foreach (char character in argument)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }

            quoted.Append('\\', character == '"' ? (backslashes * 2) + 1 : backslashes);
            quoted.Append(character);
            backslashes = 0;
        }

        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }

    /// <summary>The arguments of <paramref name="line"/>, read as the C runtime reads them.</summary>
    public static IReadOnlyList<string> Split(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var arguments = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        bool any = false;
        for (int index = 0; index < line.Length; index++)
        {
            char character = line[index];
            if (character == '\\')
            {
                int run = 1;
                while (index + run < line.Length && line[index + run] == '\\')
                {
                    run++;
                }

                bool beforeQuote = index + run < line.Length && line[index + run] == '"';
                current.Append('\\', beforeQuote ? run / 2 : run);
                index += run - 1;
                if (beforeQuote && run % 2 == 1)
                {
                    current.Append('"');
                    index++;
                }

                any = true;
            }
            else if (character == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (!quoted && char.IsWhiteSpace(character))
            {
                if (any)
                {
                    arguments.Add(current.ToString());
                    current.Clear();
                    any = false;
                }
            }
            else
            {
                current.Append(character);
                any = true;
            }
        }

        if (any)
        {
            arguments.Add(current.ToString());
        }

        return arguments;
    }
}
