using System.IO.Compression;
using System.Text;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// The text of a PDF where reading it is cheap (2026-12-03): the content streams, inflated when they are Flate-compressed, and in
/// them the strings shown between <c>BT</c> and <c>ET</c> (<c>Tj</c>, <c>TJ</c>, <c>'</c>, <c>"</c>), a new line where the text moves
/// down. That reads PDFs whose fonts use a simple encoding, as most made from text do; a scanned PDF, or one whose fonts map glyphs
/// through embedded tables, gives too little readable text, and then none is returned. Inflating is bounded per stream and in all.
/// </summary>
internal static class PdfText
{
    /// <summary>The most bytes one stream inflates to.</summary>
    public const int MaxStreamBytes = 4 * 1024 * 1024;

    /// <summary>The most bytes all streams inflate to.</summary>
    public const int MaxTotalBytes = 16 * 1024 * 1024;

    /// <summary>Whether <paramref name="body"/> is a PDF.</summary>
    public static bool IsPdf(ReadOnlySpan<byte> body) => body.StartsWith("%PDF-"u8);

    /// <summary>The PDF's text, or null when too little of it could be read.</summary>
    public static string? Read(byte[] body)
    {
        var text = new StringBuilder();
        long inflated = 0;
        int at = 0;
        while (inflated < MaxTotalBytes && Next(body, at) is (int start, int end, bool flate))
        {
            at = end;
            byte[]? content = flate ? Inflate(body.AsSpan(start, end - start)) : body[start..end];
            if (content is null)
            {
                continue;
            }

            inflated += content.Length;
            Show(Encoding.Latin1.GetString(content), text);
        }

        string read = string.Join('\n', text.ToString().Split('\n').Select(static line => line.TrimEnd()).Where(static line => line.Length > 0));
        int letters = read.Count(char.IsLetterOrDigit);
        return read.Length >= 20 && letters >= read.Length * 0.6 ? read : null;
    }

    /// <summary>The next stream's data from <paramref name="from"/>, and whether its dictionary names Flate.</summary>
    private static (int Start, int End, bool Flate)? Next(byte[] body, int from)
    {
        int keyword = body.AsSpan(from).IndexOf("stream"u8);
        while (keyword >= 0)
        {
            int at = from + keyword;
            bool whole = at > 0 && body[at - 1] is (byte)'>' or (byte)'\n' or (byte)'\r' or (byte)' ';
            int start = at + 6;
            if (whole && start < body.Length && body[start] is (byte)'\r' or (byte)'\n')
            {
                start += body[start] == '\r' && start + 1 < body.Length && body[start + 1] == '\n' ? 2 : 1;
                int end = body.AsSpan(start).IndexOf("endstream"u8);
                if (end < 0)
                {
                    return null;
                }

                int dictionary = body.AsSpan(Math.Max(0, at - 1024), Math.Min(at, 1024)).LastIndexOf("<<"u8);
                bool flate = dictionary >= 0 && body.AsSpan(Math.Max(0, at - 1024) + dictionary, at - (Math.Max(0, at - 1024) + dictionary)).IndexOf("/FlateDecode"u8) >= 0;
                return (start, start + end, flate);
            }

            from = at + 6;
            keyword = body.AsSpan(from).IndexOf("stream"u8);
        }

        return null;
    }

    private static byte[]? Inflate(ReadOnlySpan<byte> data)
    {
        try
        {
            using var input = new MemoryStream(data.ToArray(), writable: false);
            using var inflater = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] chunk = new byte[16 * 1024];
            int read;
            while ((read = inflater.Read(chunk)) > 0)
            {
                if (output.Length + read > MaxStreamBytes)
                {
                    return null;
                }

                output.Write(chunk, 0, read);
            }

            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Appends the strings a content stream shows, a line where the text moves to a new line.</summary>
    private static void Show(string content, StringBuilder text)
    {
        bool inText = false;
        var pending = new StringBuilder();
        for (int index = 0; index < content.Length; index++)
        {
            char c = content[index];
            if (c == '(' && inText)
            {
                index = Literal(content, index, pending);
            }
            else if (c == '%')
            {
                while (index < content.Length && content[index] is not '\n' and not '\r')
                {
                    index++;
                }
            }
            else if (IsOperator(content, index, "BT"))
            {
                inText = true;
            }
            else if (IsOperator(content, index, "ET"))
            {
                inText = false;
                Flush(pending, text, newLine: true);
            }
            else if (inText && (IsOperator(content, index, "Td") || IsOperator(content, index, "TD")))
            {
                // A move along the line is a space between words; a move down is a new line.
                string[] operands = content[Math.Max(0, index - 48)..index].Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);
                bool down = operands.Length == 0 || !double.TryParse(operands[^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double y) || Math.Abs(y) > 0.01;
                if (down)
                {
                    Flush(pending, text, newLine: true);
                }
                else if (pending.Length > 0 && pending[^1] != ' ')
                {
                    pending.Append(' ');
                }
            }
            else if (inText && (IsOperator(content, index, "T*") || IsOperator(content, index, "'") || IsOperator(content, index, "\"")))
            {
                Flush(pending, text, newLine: true);
            }
        }

        Flush(pending, text, newLine: true);
    }

    private static void Flush(StringBuilder pending, StringBuilder text, bool newLine)
    {
        if (pending.Length > 0)
        {
            text.Append(pending);
            pending.Clear();
            if (newLine)
            {
                text.Append('\n');
            }
        }
    }

    private static bool IsOperator(string content, int index, string name) =>
        string.CompareOrdinal(content, index, name, 0, name.Length) == 0
        && (index == 0 || char.IsWhiteSpace(content[index - 1]) || content[index - 1] is ')' or ']' or '>')
        && (index + name.Length >= content.Length || char.IsWhiteSpace(content[index + name.Length]));

    /// <summary>Reads a literal string from its <c>(</c>, nested parentheses and escapes honoured; returns the index of its <c>)</c>.</summary>
    private static int Literal(string content, int open, StringBuilder into)
    {
        int depth = 0;
        for (int index = open; index < content.Length; index++)
        {
            char c = content[index];
            if (c == '\\' && index + 1 < content.Length)
            {
                char next = content[++index];
                if (next is >= '0' and <= '7')
                {
                    int value = 0, digits = 0;
                    while (digits < 3 && index < content.Length && content[index] is >= '0' and <= '7')
                    {
                        value = (value * 8) + (content[index++] - '0');
                        digits++;
                    }

                    index--;
                    into.Append((char)(value & 0xFF));
                }
                else
                {
                    into.Append(next switch { 'n' => '\n', 'r' => ' ', 't' => ' ', 'b' or 'f' => ' ', '\r' or '\n' => '\0', _ => next });
                    if (into.Length > 0 && into[^1] == '\0')
                    {
                        into.Length--;
                    }
                }
            }
            else if (c == '(')
            {
                if (depth++ > 0)
                {
                    into.Append(c);
                }
            }
            else if (c == ')')
            {
                if (--depth == 0)
                {
                    return index;
                }

                into.Append(c);
            }
            else if (depth > 0)
            {
                into.Append(c);
            }
        }

        return content.Length;
    }
}
