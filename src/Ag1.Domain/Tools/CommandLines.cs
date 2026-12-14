using System.Text;

namespace Ag1.Domain.Tools;

/// <summary>How an argument is written into a Windows command line so that the C runtime's parser gives it back exactly.</summary>
public static class CommandLines
{
    /// <summary>Appends <paramref name="argument"/> in quotes, its backslashes and quotes escaped as the C runtime reads them.</summary>
    public static void AppendQuoted(StringBuilder line, string argument)
    {
        line.Append('"');
        int backslashes = 0;
        foreach (char c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            // Backslashes are literal unless they precede a quote, where each must be doubled.
            line.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes);
            backslashes = 0;
            line.Append(c);
        }

        line.Append('\\', backslashes * 2).Append('"');
    }
}
