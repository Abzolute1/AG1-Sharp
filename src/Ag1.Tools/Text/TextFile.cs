using System.Text;

namespace Ag1.Tools.Text;

/// <summary>
/// How the tools treat a file's bytes as text: in one of the encodings of <see cref="TextEncoding"/>, which its byte
/// order mark declares, UTF-8 when it has none (audit T7).
/// </summary>
public static class TextFile
{
    /// <summary>How many leading bytes are looked at to tell text from binary.</summary>
    public const int ProbeBytes = 8 * 1024;

    /// <summary>
    /// Whether the content is not text: a NUL character among its first <see cref="ProbeBytes"/> bytes. In UTF-16, which
    /// its byte order mark declares, that is a NUL code unit; in anything else a NUL byte.
    /// </summary>
    public static bool LooksBinary(ReadOnlySpan<byte> content)
    {
        ReadOnlySpan<byte> probe = content[..Math.Min(content.Length, ProbeBytes)];
        if (!TextEncoding.Detect(probe).IsUtf16)
        {
            return probe.Contains((byte)0);
        }

        for (int at = 2; at + 1 < probe.Length; at += 2)
        {
            if (probe[at] == 0 && probe[at + 1] == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Decodes content that must be well-formed in the encoding its byte order mark declares (UTF-8 without one), so
    /// that encoding it again with <see cref="Encode"/> gives back exactly the same bytes. Returns false when it is not.
    /// </summary>
    public static bool TryDecode(ReadOnlySpan<byte> content, out string text, out TextEncoding encoding)
    {
        encoding = TextEncoding.Detect(content);
        try
        {
            text = encoding.Strict.GetString(content[encoding.Preamble.Count..]);
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            return false;
        }
    }

    /// <summary>The bytes of <paramref name="text"/> in <paramref name="encoding"/>, behind its byte order mark.</summary>
    public static byte[] Encode(string text, TextEncoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        byte[] body = encoding.Strict.GetBytes(text);
        return [.. encoding.Preamble, .. body];
    }

    /// <summary>
    /// Decodes content for display in the encoding its byte order mark declares (UTF-8 without one); a sequence that is
    /// not well-formed becomes U+FFFD.
    /// </summary>
    public static string DecodeForDisplay(ReadOnlySpan<byte> content)
    {
        TextEncoding encoding = TextEncoding.Detect(content);
        return encoding.Display.GetString(content[encoding.Preamble.Count..]);
    }

    /// <summary>Decodes UTF-8 for display, without a byte order mark it may start with; a sequence that is not UTF-8 becomes U+FFFD.</summary>
    public static string DecodeUtf8ForDisplay(ReadOnlySpan<byte> content) =>
        TextEncoding.Utf8Bom.Display.GetString(content.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? content[3..] : content);

    /// <summary>
    /// The lines of a text as <c>read</c> numbers them: split at line feeds, a carriage return before one dropped.
    /// Text after the last line feed is a line when it is not empty.
    /// </summary>
    public static IEnumerable<string> Lines(string text)
    {
        int start = 0;
        while (start < text.Length)
        {
            int feed = text.IndexOf('\n', start);
            int end = feed < 0 ? text.Length : feed;
            yield return text[start..(end > start && text[end - 1] == '\r' ? end - 1 : end)];
            start = feed < 0 ? text.Length : feed + 1;
        }
    }

    /// <summary>The number of bytes <paramref name="text"/> has as UTF-8.</summary>
    public static int ByteCount(string text) => Encoding.UTF8.GetByteCount(text);

    /// <summary>
    /// The longest prefix of <paramref name="text"/> that is at most <paramref name="maxBytes"/> bytes of UTF-8
    /// and does not split a character.
    /// </summary>
    public static string Prefix(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        int bytes = 0;
        int index = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > maxBytes)
            {
                break;
            }

            bytes += rune.Utf8SequenceLength;
            index += rune.Utf16SequenceLength;
        }

        return text[..index];
    }

    /// <summary>The longest suffix of <paramref name="text"/> that is at most <paramref name="maxBytes"/> bytes of UTF-8 and does not split a character.</summary>
    public static string Suffix(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        int bytes = 0;
        int index = text.Length;
        while (index > 0)
        {
            int start = index > 1 && char.IsLowSurrogate(text[index - 1]) && char.IsHighSurrogate(text[index - 2]) ? index - 2 : index - 1;
            int size = Encoding.UTF8.GetByteCount(text.AsSpan(start, index - start));
            if (bytes + size > maxBytes)
            {
                break;
            }

            bytes += size;
            index = start;
        }

        return text[index..];
    }
}
