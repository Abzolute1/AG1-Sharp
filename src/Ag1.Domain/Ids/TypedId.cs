using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ag1.Domain.Errors;

namespace Ag1.Domain.Ids;

/// <summary>
/// Formatting and strict parsing of identifiers: <c>&lt;prefix&gt;_&lt;32 lowercase hex&gt;</c> (design spec §7.11).
/// A wrong prefix, a wrong length and uppercase digits are all rejected, so an identifier has exactly one text form.
/// </summary>
public static class TypedId
{
    /// <summary>The number of hex digits after the underscore.</summary>
    public const int HexLength = 32;

    private const int PrefixLength = 3;
    private const int TextLength = PrefixLength + 1 + HexLength;

    /// <summary>Renders an identifier.</summary>
    public static string Format<T>(T id)
        where T : struct, ITypedId<T> =>
        string.Create(CultureInfo.InvariantCulture, $"{T.Prefix}_{id.Value:x32}");

    /// <summary>Parses an identifier.</summary>
    /// <exception cref="MalformedValueException">The text is not a well-formed identifier of type <typeparamref name="T"/>.</exception>
    public static T Parse<T>(string text)
        where T : struct, ITypedId<T> =>
        TryParse(text, out T id)
            ? id
            : throw new MalformedValueException(
                ErrorCodes.IdMalformed,
                string.Create(CultureInfo.InvariantCulture, $"Expected '{T.Prefix}_' followed by 32 lowercase hex digits."));

    /// <summary>Parses an identifier without throwing.</summary>
    public static bool TryParse<T>([NotNullWhen(true)] string? text, out T id)
        where T : struct, ITypedId<T>
    {
        id = default;
        if (text is null
            || text.Length != TextLength
            || text[PrefixLength] != '_'
            || !text.StartsWith(T.Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        UInt128 value = 0;
        foreach (char c in text.AsSpan(PrefixLength + 1))
        {
            int nibble = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => c - 'a' + 10,
                _ => -1,
            };
            if (nibble < 0)
            {
                return false;
            }

            value = (value << 4) | (uint)nibble;
        }

        id = T.FromValue(value);
        return true;
    }
}
