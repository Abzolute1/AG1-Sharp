using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// The registry's text made safe to show (the owner's request of 2026-12-03): everything a publisher wrote is untrusted, so it is kept
/// as plain text only, without markup, control or direction characters, its spaces collapsed, and cut to a bound. It is shown to a
/// person and never given to a model.
/// </summary>
internal static partial class CatalogText
{
    /// <summary>The bound of a one-line description in a list.</summary>
    public const int Line = 200;

    /// <summary>The bound of a full description.</summary>
    public const int About = 1_000;

    /// <summary>The bound of a name, a publisher, a version or an input's name.</summary>
    public const int Short = 100;

    /// <summary><paramref name="text"/> as plain text of at most <paramref name="max"/> characters; null when nothing is left.</summary>
    public static string? Clean(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        string bounded = text.Length > 16 * max ? text[..(16 * max)] : text;
        string plain = MarkdownLink().Replace(Tag().Replace(bounded, " "), "${text}");
        var kept = new StringBuilder(plain.Length);
        bool space = false;
        foreach (Rune rune in plain.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsWhiteSpace(rune) || category is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                space = kept.Length > 0;
                continue;
            }

            if (category is UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned
                || rune.Value is '`' or '*' or '<' or '>')
            {
                continue;
            }

            if (space)
            {
                kept.Append(' ');
                space = false;
            }

            kept.Append(rune.ToString());
        }

        string result = kept.ToString().Trim();
        if (result.Length == 0)
        {
            return null;
        }

        return result.Length <= max ? result : string.Concat(result.AsSpan(0, CutAt(result, max - 1)).TrimEnd(), "…");
    }

    /// <summary>An https address of at most 512 characters with no user information, as text; null for anything else.</summary>
    public static string? Https(string? address)
    {
        if (address is null || address.Length > 512 || !Uri.TryCreate(address, UriKind.Absolute, out Uri? parsed)
            || !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) || parsed.UserInfo.Length > 0
            || address.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            return null;
        }

        return parsed.AbsoluteUri;
    }

    /// <summary>A string member of <paramref name="element"/>, or null.</summary>
    public static string? Member(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A boolean member of <paramref name="element"/>, false when absent.</summary>
    public static bool Flag(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    /// <summary>An array member of <paramref name="element"/>'s items, at most <paramref name="max"/>; none when absent.</summary>
    public static IEnumerable<JsonElement> Items(JsonElement element, string name, int max) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Take(max)
            : [];

    /// <summary>Where to cut so that a pair of surrogates is never split.</summary>
    private static int CutAt(string text, int length) => length > 0 && char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;

    [GeneratedRegex(@"<[^<>]{0,512}>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Tag();

    [GeneratedRegex(@"!?\[(?<text>[^\[\]]{0,512})\]\([^()\s]{0,1024}\)", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MarkdownLink();
}
