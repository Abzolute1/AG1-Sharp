using System.Text;

namespace Ag1.Domain.Canonical;

/// <summary>
/// Decodes a JSON string token and re-encodes it with the minimal escapes of rule 5. Surrogate escapes must form
/// valid pairs; a lone half is rejected rather than replaced.
/// </summary>
internal static class CanonicalString
{
    /// <summary>
    /// Emits the quoted canonical form of a string token and returns its decoded text.
    /// </summary>
    /// <param name="token">The token's bytes without the surrounding quotes; already known to be valid UTF-8.</param>
    /// <param name="escaped">Whether the token contains a backslash.</param>
    /// <param name="output">Receives the canonical bytes.</param>
    /// <param name="text">The decoded string (used to order and compare member names).</param>
    public static CanonicalJsonRejection Write(
        ReadOnlySpan<byte> token,
        bool escaped,
        CanonicalBuffer output,
        out string text)
    {
        if (escaped)
        {
            CanonicalJsonRejection rejection = Unescape(token, out text);
            if (rejection != CanonicalJsonRejection.None)
            {
                return rejection;
            }
        }
        else
        {
            text = Encoding.UTF8.GetString(token);
        }

        output.Append((byte)'"');
        ReadOnlySpan<char> remaining = text;
        while (!remaining.IsEmpty)
        {
            int special = IndexOfSpecial(remaining);
            ReadOnlySpan<char> literal = special < 0 ? remaining : remaining[..special];
            if (!literal.IsEmpty)
            {
                Span<byte> destination = output.Reserve(Encoding.UTF8.GetByteCount(literal));
                Encoding.UTF8.GetBytes(literal, destination);
            }

            if (special < 0)
            {
                break;
            }

            AppendEscape(remaining[special], output);
            remaining = remaining[(special + 1)..];
        }

        output.Append((byte)'"');
        return CanonicalJsonRejection.None;
    }

    private static int IndexOfSpecial(ReadOnlySpan<char> text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is < '\u0020' or '"' or '\\')
            {
                return i;
            }
        }

        return -1;
    }

    private static void AppendEscape(char c, CanonicalBuffer output)
    {
        switch (c)
        {
            case '"':
                output.Append("\\\""u8);
                break;
            case '\\':
                output.Append("\\\\"u8);
                break;
            case '\b':
                output.Append("\\b"u8);
                break;
            case '\t':
                output.Append("\\t"u8);
                break;
            case '\n':
                output.Append("\\n"u8);
                break;
            case '\f':
                output.Append("\\f"u8);
                break;
            case '\r':
                output.Append("\\r"u8);
                break;
            default:
                output.Append("\\u00"u8);
                output.Append(HexDigit(c >> 4));
                output.Append(HexDigit(c & 0xF));
                break;
        }
    }

    private static byte HexDigit(int nibble) => (byte)(nibble < 10 ? '0' + nibble : 'a' + nibble - 10);

    private static CanonicalJsonRejection Unescape(ReadOnlySpan<byte> token, out string text)
    {
        var builder = new StringBuilder(token.Length);
        text = string.Empty;
        int position = 0;
        while (position < token.Length)
        {
            int backslash = token[position..].IndexOf((byte)'\\');
            if (backslash < 0)
            {
                builder.Append(Encoding.UTF8.GetString(token[position..]));
                break;
            }

            builder.Append(Encoding.UTF8.GetString(token.Slice(position, backslash)));
            position += backslash + 1;
            if (position >= token.Length)
            {
                return CanonicalJsonRejection.InvalidJson;
            }

            byte kind = token[position++];
            if (kind != (byte)'u')
            {
                if (!TryMapSimpleEscape(kind, out char simple))
                {
                    return CanonicalJsonRejection.InvalidJson;
                }

                builder.Append(simple);
                continue;
            }

            CanonicalJsonRejection rejection = ReadUnicodeEscape(token, ref position, builder);
            if (rejection != CanonicalJsonRejection.None)
            {
                return rejection;
            }
        }

        text = builder.ToString();
        return CanonicalJsonRejection.None;
    }

    private static bool TryMapSimpleEscape(byte kind, out char value)
    {
        value = kind switch
        {
            (byte)'"' => '"',
            (byte)'\\' => '\\',
            (byte)'/' => '/',
            (byte)'b' => '\b',
            (byte)'f' => '\f',
            (byte)'n' => '\n',
            (byte)'r' => '\r',
            (byte)'t' => '\t',
            _ => '\0',
        };
        return value != '\0';
    }

    /// <summary>Reads the four hex digits after <c>\u</c>, and the second half of a surrogate pair when one is required.</summary>
    private static CanonicalJsonRejection ReadUnicodeEscape(ReadOnlySpan<byte> token, ref int position, StringBuilder builder)
    {
        if (!TryReadCodeUnit(token, position, out char unit))
        {
            return CanonicalJsonRejection.InvalidJson;
        }

        position += 4;
        if (char.IsLowSurrogate(unit))
        {
            return CanonicalJsonRejection.UnpairedSurrogate;
        }

        if (!char.IsHighSurrogate(unit))
        {
            builder.Append(unit);
            return CanonicalJsonRejection.None;
        }

        bool followedByEscape = position + 6 <= token.Length
            && token[position] == (byte)'\\'
            && token[position + 1] == (byte)'u';
        if (!followedByEscape
            || !TryReadCodeUnit(token, position + 2, out char low)
            || !char.IsLowSurrogate(low))
        {
            return CanonicalJsonRejection.UnpairedSurrogate;
        }

        position += 6;
        builder.Append(unit).Append(low);
        return CanonicalJsonRejection.None;
    }

    private static bool TryReadCodeUnit(ReadOnlySpan<byte> token, int position, out char unit)
    {
        unit = '\0';
        if (position + 4 > token.Length)
        {
            return false;
        }

        int value = 0;
        for (int i = 0; i < 4; i++)
        {
            int digit = token[position + i] switch
            {
                >= (byte)'0' and <= (byte)'9' and var d => d - '0',
                >= (byte)'a' and <= (byte)'f' and var d => d - 'a' + 10,
                >= (byte)'A' and <= (byte)'F' and var d => d - 'A' + 10,
                _ => -1,
            };
            if (digit < 0)
            {
                return false;
            }

            value = (value << 4) | digit;
        }

        unit = (char)value;
        return true;
    }
}
