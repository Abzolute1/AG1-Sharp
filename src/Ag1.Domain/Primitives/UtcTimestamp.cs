using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ag1.Domain.Errors;

namespace Ag1.Domain.Primitives;

/// <summary>
/// The one timestamp text form: UTC, <c>yyyy-MM-ddTHH:mm:ss.fffffffZ</c> (design spec §7.11). It is fixed width,
/// so ordinal string order is chronological order, which the journal relies on for expiry comparisons.
/// </summary>
public static class UtcTimestamp
{
    /// <summary>The number of characters in a timestamp.</summary>
    public const int TextLength = 28;

    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    /// <summary>Formats an instant; any offset is converted to UTC first.</summary>
    public static string ToText(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>Parses the exact text form.</summary>
    /// <exception cref="MalformedValueException">The text is not in the required form.</exception>
    public static DateTimeOffset Parse(string text) =>
        TryParse(text, out DateTimeOffset instant)
            ? instant
            : throw new MalformedValueException(ErrorCodes.TimestampMalformed, "A timestamp is UTC in the form yyyy-MM-ddTHH:mm:ss.fffffffZ.");

    /// <summary>Parses the exact text form without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out DateTimeOffset instant)
    {
        instant = default;
        if (text is null || text.Length != TextLength)
        {
            return false;
        }

        if (!DateTime.TryParseExact(
                text,
                Format,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTime utc))
        {
            return false;
        }

        instant = new DateTimeOffset(utc, TimeSpan.Zero);
        return true;
    }
}
