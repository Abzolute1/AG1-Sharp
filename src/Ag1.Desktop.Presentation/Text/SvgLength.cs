using System.Globalization;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>Reads SVG's lengths in the drawing's units: a number, with <c>px</c>, an absolute unit, <c>em</c>, <c>ex</c>, <c>rem</c> or a percentage.</summary>
internal static class SvgLength
{
    // A browser's font size when nothing says one, and what rem is relative to in a drawing on its own.
    private const double Medium = 16;

    // Beyond these a length is read as not given, so nothing computed from it overflows.
    private const double Largest = 1e9;

    /// <summary>
    /// The length <paramref name="text"/> says, an <c>em</c> being <paramref name="fontSize"/> and 100% being
    /// <paramref name="percentOf"/>; null when it says none that can be read.
    /// </summary>
    public static double? Parse(string? text, double fontSize, double percentOf)
    {
        string value = (text ?? string.Empty).Trim();
        int unit = value.Length;
        while (unit > 0 && (char.IsAsciiLetter(value[unit - 1]) || value[unit - 1] == '%'))
        {
            unit--;
        }

        if (!double.TryParse(value.AsSpan(0, unit), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number))
        {
            return null;
        }

        double? scale = value[unit..].ToLowerInvariant() switch
        {
            "" or "px" => 1,
            "pt" => 96d / 72,
            "pc" => 16,
            "mm" => 96 / 25.4,
            "cm" => 96 / 2.54,
            "in" => 96,
            "q" => 96 / 101.6,
            "em" => fontSize,
            "ex" => fontSize / 2,
            "rem" => Medium,
            "%" => percentOf / 100,
            _ => null,
        };
        double? length = number * scale;
        return length is { } read && double.IsFinite(read) && Math.Abs(read) <= Largest ? read : null;
    }

    /// <summary>
    /// The list of lengths an attribute such as <c>x</c> or <c>dy</c> holds, one per character it moves; empty when it holds none,
    /// null when any of them cannot be read.
    /// </summary>
    public static double[]? List(string? text, double fontSize, double percentOf)
    {
        string[] words = (text ?? string.Empty).Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        double[] lengths = new double[words.Length];
        for (int index = 0; index < words.Length; index++)
        {
            if (Parse(words[index], fontSize, percentOf) is not { } length)
            {
                return null;
            }

            lengths[index] = length;
        }

        return lengths;
    }

    /// <summary>
    /// The font size <paramref name="text"/> says, in the drawing's units, against its parent's of <paramref name="parent"/>:
    /// a length, a percentage or <c>em</c> of the parent's, or a CSS size word; null when it says none, or none above zero.
    /// </summary>
    public static double? FontSize(string? text, double parent)
    {
        string value = (text ?? string.Empty).Trim().ToLowerInvariant();
        double? size = value switch
        {
            "xx-small" => 9,
            "x-small" => 10,
            "small" => 13,
            "medium" => Medium,
            "large" => 18,
            "x-large" => 24,
            "xx-large" => 32,
            "xxx-large" => 48,
            "smaller" => parent / 1.2,
            "larger" => parent * 1.2,
            _ => Parse(value, parent, parent),
        };
        return size is > 0 ? size : null;
    }
}
