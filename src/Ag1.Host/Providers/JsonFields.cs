using System.Globalization;
using System.Text.Json;

namespace Ag1.Host.Providers;

/// <summary>
/// Reads one member of an untrusted JSON answer along a dotted path, as the catalog names it (provider setup of 2026-12-03). Nothing
/// here interprets what it finds beyond its type: a member of another type, or missing, is null.
/// </summary>
internal static class JsonFields
{
    /// <summary>The member at <paramref name="path"/> in <paramref name="root"/>; null when a part is missing or not an object.</summary>
    public static JsonElement? Find(JsonElement root, string? path)
    {
        if (path is null)
        {
            return null;
        }

        JsonElement at = root;
        foreach (string part in path.Split('.'))
        {
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(part, out JsonElement next))
            {
                return null;
            }

            at = next;
        }

        return at;
    }

    /// <summary>The string at <paramref name="path"/>, or null.</summary>
    public static string? Text(JsonElement root, string? path) => Find(root, path) is { ValueKind: JsonValueKind.String } found ? found.GetString() : null;

    /// <summary>The whole number at <paramref name="path"/> within <paramref name="min"/> and <paramref name="max"/>, or null.</summary>
    public static int? Number(JsonElement root, string? path, int min, int max) =>
        Find(root, path) is { ValueKind: JsonValueKind.Number } found && found.TryGetInt32(out int value) && value >= min && value <= max ? value : null;

    /// <summary>The non-negative decimal at <paramref name="path"/>, as a number or a numeric string, or null.</summary>
    public static decimal? Price(JsonElement root, string? path)
    {
        decimal value;
        switch (Find(root, path))
        {
            case { ValueKind: JsonValueKind.Number } number when number.TryGetDecimal(out value):
                break;
            case { ValueKind: JsonValueKind.String } text when decimal.TryParse(text.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value):
                break;
            default:
                return null;
        }

        return value >= 0 ? value : null;
    }

    /// <summary>The boolean at <paramref name="path"/>, or null.</summary>
    public static bool? Flag(JsonElement root, string? path) => Find(root, path) switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        _ => null,
    };

    /// <summary>
    /// The level words at <paramref name="path"/>: an array of strings (<c>array</c>), or an object whose members are levels each with
    /// <c>supported</c> true (<c>supportedFlags</c>); each a lower-case word of at most 16 letters, at most 12 of them; null when absent.
    /// </summary>
    public static IReadOnlyList<string>? Levels(JsonElement root, string? path, string? shape)
    {
        JsonElement? found = Find(root, path);
        IEnumerable<string>? words = (shape, found) switch
        {
            ("array", { ValueKind: JsonValueKind.Array } array) => array.EnumerateArray().Where(static item => item.ValueKind == JsonValueKind.String).Select(static item => item.GetString() ?? string.Empty),
            ("supportedFlags", { ValueKind: JsonValueKind.Object } flags) => flags.EnumerateObject()
                .Where(static member => member.Value.ValueKind == JsonValueKind.Object && member.Value.TryGetProperty("supported", out JsonElement supported) && supported.ValueKind == JsonValueKind.True)
                .Select(static member => member.Name),
            _ => null,
        };

        return words is null ? null : [.. words.Where(static word => word.Length is > 0 and <= 16 && word.All(char.IsAsciiLetterLower)).Distinct(StringComparer.Ordinal).Take(12)];
    }
}
