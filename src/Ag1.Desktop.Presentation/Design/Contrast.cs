using System.Globalization;

namespace Ag1.Desktop.Presentation.Design;

/// <summary>The WCAG 2.x contrast ratio of two sRGB colours (contract 9 (d): every text pair at least 4.5:1).</summary>
public static class Contrast
{
    /// <summary>The ratio every text and surface pair must reach.</summary>
    public const double Minimum = 4.5;

    /// <summary>The contrast ratio of two <c>#rrggbb</c> colours, from 1 to 21.</summary>
    /// <exception cref="FormatException">A value is not <c>#rrggbb</c>.</exception>
    public static double Ratio(string first, string second)
    {
        double a = Luminance(first);
        double b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>The relative luminance of a <c>#rrggbb</c> colour.</summary>
    /// <exception cref="FormatException">The value is not <c>#rrggbb</c>.</exception>
    public static double Luminance(string colour)
    {
        ArgumentNullException.ThrowIfNull(colour);
        if (colour.Length != 7 || colour[0] != '#' || !int.TryParse(colour.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
        {
            throw new FormatException($"'{colour}' is not a colour of the form #rrggbb.");
        }

        return (0.2126 * Channel(rgb >> 16)) + (0.7152 * Channel(rgb >> 8)) + (0.0722 * Channel(rgb));
    }

    private static double Channel(int value)
    {
        double c = (value & 0xff) / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
