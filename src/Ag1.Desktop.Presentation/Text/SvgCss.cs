using System.Collections.Frozen;
using System.Text;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// The small CSS reader of a model's drawing: declarations as a <c>style</c> attribute or a <c>style</c> element's rule holds
/// them, kept only for the presentation properties the drawing's renderer draws and the few that shape its text, each value
/// passing the same check an attribute passes and naming no function but a colour or a reference to the drawing's own id.
/// Nothing it reads is ever fetched, and the CSS itself never reaches the renderer.
/// </summary>
internal static class SvgCss
{
    /// <summary>The properties of a drawing's text that a style may set besides the presentation ones.</summary>
    public static readonly FrozenSet<string> TextProperties = new[]
    {
        "font-family", "font-size", "font-weight", "font-style", "text-anchor", "dominant-baseline", "alignment-baseline", "writing-mode",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Functions = new[] { "url", "rgb", "rgba", "hsl", "hsla" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> Keywords = new[] { "initial", "unset", "revert", "revert-layer" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The declarations of <paramref name="block"/> that may be kept, in order, property names in lower case, the <c>font</c>
    /// shorthand given as its four longhands. A declaration that cannot be read or is not allowed is left out alone.
    /// </summary>
    public static List<(string Property, string Value)> Declarations(string block)
    {
        var kept = new List<(string Property, string Value)>();
        foreach (string declaration in Split(block))
        {
            int colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            string property = declaration[..colon].Trim().ToLowerInvariant();
            string value = Important(declaration[(colon + 1)..].Trim());
            if (!IsAllowedValue(value))
            {
                continue;
            }

            if (string.Equals(property, "font", StringComparison.Ordinal))
            {
                kept.AddRange(Font(value));
            }
            else if (SvgPruner.IsPresentation(property) || TextProperties.Contains(property))
            {
                kept.Add((property, value));
            }
        }

        return kept;
    }

    /// <summary>
    /// Whether a style's value may be kept: what an attribute's value must be (<see cref="SvgPruner.IsSafe"/>), no braces or
    /// semicolons, no CSS-wide keyword, and no function but <c>url</c> and the colour functions.
    /// </summary>
    public static bool IsAllowedValue(string value)
    {
        if (value.Length == 0 || value.AsSpan().IndexOfAny("{};") >= 0 || Keywords.Contains(value) || !SvgPruner.IsSafe(value))
        {
            return false;
        }

        for (int open = value.IndexOf('(', StringComparison.Ordinal); open >= 0; open = value.IndexOf('(', open + 1))
        {
            int start = open;
            while (start > 0 && (char.IsAsciiLetter(value[start - 1]) || value[start - 1] == '-'))
            {
                start--;
            }

            if (!Functions.Contains(value[start..open]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The <c>font</c> shorthand as its longhands: <c>[style] [variant] [weight] size[/line-height] family</c>, those it does not
    /// say set to normal as CSS sets them; none when it holds no size and family.
    /// </summary>
    public static IEnumerable<(string Property, string Value)> Font(string value)
    {
        string style = "normal";
        string weight = "normal";
        string[] words = value.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index];
            string lower = word.ToLowerInvariant();
            if (lower is "italic" or "oblique")
            {
                style = "italic";
            }
            else if (lower is "bold" or "bolder" or "lighter" || (int.TryParse(word, System.Globalization.CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= 1000))
            {
                weight = lower;
            }
            else if (lower is not ("normal" or "small-caps" or "condensed" or "expanded" or "semi-condensed" or "semi-expanded"))
            {
                // The size, then a line height after a slash, which text on one line does not use, then the family.
                string tail = string.Join(' ', words[index..]);
                int end = tail.AsSpan().IndexOfAny(" /");
                string size = end < 0 ? tail : tail[..end];
                string family = end < 0 ? string.Empty : tail[end..].TrimStart();
                if (family.StartsWith('/'))
                {
                    family = family[1..].TrimStart();
                    int space = family.IndexOf(' ', StringComparison.Ordinal);
                    family = space < 0 ? string.Empty : family[(space + 1)..].TrimStart();
                }

                return family.Length == 0 || SvgLength.FontSize(size, 16) is null
                    ? []
                    : [("font-style", style), ("font-weight", weight), ("font-size", size), ("font-family", family)];
            }
        }

        return [];
    }

    /// <summary>Removes comments, and the old markers that hid a style element's text from browsers that did not read it.</summary>
    public static string Uncommented(string css)
    {
        var text = new StringBuilder(css.Length);
        int at = 0;
        while (at < css.Length)
        {
            int start = css.IndexOf("/*", at, StringComparison.Ordinal);
            if (start < 0)
            {
                text.Append(css, at, css.Length - at);
                break;
            }

            text.Append(css, at, start - at).Append(' ');
            int end = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
            at = end < 0 ? css.Length : end + 2;
        }

        return text.Replace("<!--", " ").Replace("-->", " ").ToString();
    }

    private static string Important(string value)
    {
        int bang = value.LastIndexOf('!');
        return bang >= 0 && string.Equals(value[(bang + 1)..].Trim(), "important", StringComparison.OrdinalIgnoreCase) ? value[..bang].TrimEnd() : value;
    }

    /// <summary>The declarations of a block, split at each semicolon outside quotes and brackets.</summary>
    private static IEnumerable<string> Split(string block)
    {
        int start = 0;
        int depth = 0;
        char quote = '\0';
        for (int index = 0; index < block.Length; index++)
        {
            char c = block[index];
            if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (c == ';' && depth == 0)
            {
                yield return block[start..index];
                start = index + 1;
            }
        }

        yield return block[start..];
    }
}
