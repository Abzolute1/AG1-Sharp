using System.Text;
using Ag1.Domain.Errors;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// Builds the command line of a child from its arguments, quoted so that the standard Windows argument parser
/// returns exactly the arguments that were given. The launcher never passes a model-supplied string as a whole
/// command line.
/// </summary>
internal static class CommandLine
{
    /// <summary>The longest command line the operating system accepts, in characters.</summary>
    public const int MaxLength = 32_766;

    public static string Build(string executablePath, IReadOnlyList<string> arguments)
    {
        var line = new StringBuilder();
        Append(line, executablePath);
        foreach (string argument in arguments)
        {
            line.Append(' ');
            Append(line, argument);
        }

        return line.Length <= MaxLength
            ? line.ToString()
            : throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"The command line is {line.Length} characters; the limit is {MaxLength}.");
    }

    private static void Append(StringBuilder line, string argument)
    {
        if (argument.Contains('\0', StringComparison.Ordinal))
        {
            throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, "An argument contains a NUL character.");
        }

        if (argument.Length > 0 && argument.AsSpan().IndexOfAny(' ', '\t', '"') < 0)
        {
            line.Append(argument);
            return;
        }

        // Backslashes are literal unless they precede a quote: then each is doubled, and the quote is escaped.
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
