using System.Text;

namespace Ag1.Setup.Bundle;

/// <summary>A Windows command line built from arguments, quoted so that the C runtime's parser reads back exactly those arguments.</summary>
internal static class CommandLine
{
    /// <summary>The command line for <paramref name="executable"/> with <paramref name="arguments"/>.</summary>
    public static string Build(string executable, IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        var line = new StringBuilder();
        // The program name is read up to the next quote, without escapes; a path cannot contain a quote.
        line.Append('"').Append(executable).Append('"');
        foreach (string argument in arguments)
        {
            line.Append(' ');
            Quote(argument, line);
        }

        return line.ToString();
    }

    /// <summary>Appends <paramref name="argument"/>, quoted when it must be: backslashes doubled only before a quote, quotes escaped.</summary>
    public static void Quote(string argument, StringBuilder line)
    {
        ArgumentNullException.ThrowIfNull(argument);
        ArgumentNullException.ThrowIfNull(line);
        if (argument.Length > 0 && !argument.Any(static c => c is ' ' or '\t' or '\n' or '\v' or '"'))
        {
            line.Append(argument);
            return;
        }

        line.Append('"');
        int backslashes = 0;
        foreach (char c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            line.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes);
            line.Append(c);
            backslashes = 0;
        }

        line.Append('\\', backslashes * 2);
        line.Append('"');
    }
}
