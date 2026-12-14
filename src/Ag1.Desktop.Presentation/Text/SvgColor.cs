using System.Collections.Frozen;
using System.Globalization;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// Reads a CSS colour as SVG text uses it: a name, <c>#rgb</c>, <c>#rgba</c>, <c>#rrggbb</c>, <c>#rrggbbaa</c>,
/// <c>rgb()</c>, <c>rgba()</c>, <c>hsl()</c> or <c>hsla()</c>, as 0xAARRGGBB.
/// </summary>
internal static class SvgColor
{
    /// <summary>Opaque black, SVG's default fill.</summary>
    public const uint Black = 0xFF000000;

    private const string NamedColors =
        "aliceblue f0f8ff antiquewhite faebd7 aqua 00ffff aquamarine 7fffd4 azure f0ffff beige f5f5dc bisque ffe4c4 black 000000 "
        + "blanchedalmond ffebcd blue 0000ff blueviolet 8a2be2 brown a52a2a burlywood deb887 cadetblue 5f9ea0 chartreuse 7fff00 "
        + "chocolate d2691e coral ff7f50 cornflowerblue 6495ed cornsilk fff8dc crimson dc143c cyan 00ffff darkblue 00008b "
        + "darkcyan 008b8b darkgoldenrod b8860b darkgray a9a9a9 darkgreen 006400 darkgrey a9a9a9 darkkhaki bdb76b "
        + "darkmagenta 8b008b darkolivegreen 556b2f darkorange ff8c00 darkorchid 9932cc darkred 8b0000 darksalmon e9967a "
        + "darkseagreen 8fbc8f darkslateblue 483d8b darkslategray 2f4f4f darkslategrey 2f4f4f darkturquoise 00ced1 "
        + "darkviolet 9400d3 deeppink ff1493 deepskyblue 00bfff dimgray 696969 dimgrey 696969 dodgerblue 1e90ff "
        + "firebrick b22222 floralwhite fffaf0 forestgreen 228b22 fuchsia ff00ff gainsboro dcdcdc ghostwhite f8f8ff gold ffd700 "
        + "goldenrod daa520 gray 808080 green 008000 greenyellow adff2f grey 808080 honeydew f0fff0 hotpink ff69b4 "
        + "indianred cd5c5c indigo 4b0082 ivory fffff0 khaki f0e68c lavender e6e6fa lavenderblush fff0f5 lawngreen 7cfc00 "
        + "lemonchiffon fffacd lightblue add8e6 lightcoral f08080 lightcyan e0ffff lightgoldenrodyellow fafad2 lightgray d3d3d3 "
        + "lightgreen 90ee90 lightgrey d3d3d3 lightpink ffb6c1 lightsalmon ffa07a lightseagreen 20b2aa lightskyblue 87cefa "
        + "lightslategray 778899 lightslategrey 778899 lightsteelblue b0c4de lightyellow ffffe0 lime 00ff00 limegreen 32cd32 "
        + "linen faf0e6 magenta ff00ff maroon 800000 mediumaquamarine 66cdaa mediumblue 0000cd mediumorchid ba55d3 "
        + "mediumpurple 9370db mediumseagreen 3cb371 mediumslateblue 7b68ee mediumspringgreen 00fa9a mediumturquoise 48d1cc "
        + "mediumvioletred c71585 midnightblue 191970 mintcream f5fffa mistyrose ffe4e1 moccasin ffe4b5 navajowhite ffdead "
        + "navy 000080 oldlace fdf5e6 olive 808000 olivedrab 6b8e23 orange ffa500 orangered ff4500 orchid da70d6 "
        + "palegoldenrod eee8aa palegreen 98fb98 paleturquoise afeeee palevioletred db7093 papayawhip ffefd5 peachpuff ffdab9 "
        + "peru cd853f pink ffc0cb plum dda0dd powderblue b0e0e6 purple 800080 rebeccapurple 663399 red ff0000 "
        + "rosybrown bc8f8f royalblue 4169e1 saddlebrown 8b4513 salmon fa8072 sandybrown f4a460 seagreen 2e8b57 "
        + "seashell fff5ee sienna a0522d silver c0c0c0 skyblue 87ceeb slateblue 6a5acd slategray 708090 slategrey 708090 "
        + "snow fffafa springgreen 00ff7f steelblue 4682b4 tan d2b48c teal 008080 thistle d8bfd8 tomato ff6347 "
        + "turquoise 40e0d0 violet ee82ee wheat f5deb3 white ffffff whitesmoke f5f5f5 yellow ffff00 yellowgreen 9acd32";

    private static readonly FrozenDictionary<string, uint> Named = Names();

    /// <summary>The colour <paramref name="text"/> says as 0xAARRGGBB; null when it is not a colour.</summary>
    public static uint? Parse(string? text)
    {
        string value = (text ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return null;
        }

        if (value[0] == '#')
        {
            return Hex(value.AsSpan(1));
        }

        if (string.Equals(value, "transparent", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (Named.TryGetValue(value, out uint named))
        {
            return named;
        }

        int open = value.IndexOf('(', StringComparison.Ordinal);
        if (open <= 0 || !value.EndsWith(')'))
        {
            return null;
        }

        string name = value[..open].Trim().ToLowerInvariant();
        string[] parts = value[(open + 1)..^1].Split([',', ' ', '\t', '/'], StringSplitOptions.RemoveEmptyEntries);
        return name switch
        {
            "rgb" or "rgba" when parts.Length is 3 or 4 => Rgb(parts),
            "hsl" or "hsla" when parts.Length is 3 or 4 => Hsl(parts),
            _ => null,
        };
    }

    /// <summary><paramref name="color"/> with its alpha multiplied by <paramref name="opacity"/>, held between 0 and 1.</summary>
    public static uint WithOpacity(uint color, double opacity)
    {
        double alpha = (color >> 24) * Math.Clamp(double.IsFinite(opacity) ? opacity : 1, 0, 1);
        return ((uint)Math.Round(alpha) << 24) | (color & 0xFFFFFF);
    }

    /// <summary>The colour as <c>#rrggbb</c>, its alpha left out.</summary>
    public static string Hex(uint color) => string.Create(CultureInfo.InvariantCulture, $"#{color & 0xFFFFFF:x6}");

    private static FrozenDictionary<string, uint> Names()
    {
        string[] words = NamedColors.Split(' ');
        var names = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index + 1 < words.Length; index += 2)
        {
            names[words[index]] = 0xFF000000 | uint.Parse(words[index + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        return names.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static uint? Hex(ReadOnlySpan<char> digits)
    {
        if (!uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value))
        {
            return null;
        }

        return digits.Length switch
        {
            3 => 0xFF000000 | Twice((value >> 8) & 0xF) << 16 | Twice((value >> 4) & 0xF) << 8 | Twice(value & 0xF),
            4 => Twice(value & 0xF) << 24 | Twice((value >> 12) & 0xF) << 16 | Twice((value >> 8) & 0xF) << 8 | Twice((value >> 4) & 0xF),
            6 => 0xFF000000 | value,
            8 => (value << 24) | (value >> 8),
            _ => null,
        };
    }

    private static uint Twice(uint digit) => (digit << 4) | digit;

    private static uint? Rgb(string[] parts)
    {
        uint result = Alpha(parts);
        for (int index = 0; index < 3; index++)
        {
            string part = parts[index];
            double? channel = part.EndsWith('%') ? Number(part[..^1]) * 2.55 : Number(part);
            if (channel is not { } value)
            {
                return null;
            }

            result |= (uint)Math.Round(Math.Clamp(value, 0, 255)) << (16 - (index * 8));
        }

        return result;
    }

    private static uint? Hsl(string[] parts)
    {
        string hue = parts[0].EndsWith("deg", StringComparison.OrdinalIgnoreCase) ? parts[0][..^3] : parts[0];
        if (Number(hue) is not { } h || !parts[1].EndsWith('%') || Number(parts[1][..^1]) is not { } s || !parts[2].EndsWith('%') || Number(parts[2][..^1]) is not { } l)
        {
            return null;
        }

        h = ((h % 360) + 360) % 360 / 360;
        s = Math.Clamp(s / 100, 0, 1);
        l = Math.Clamp(l / 100, 0, 1);
        double q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        double p = (2 * l) - q;
        uint result = Alpha(parts);
        result |= Channel(p, q, h + (1d / 3)) << 16;
        result |= Channel(p, q, h) << 8;
        result |= Channel(p, q, h - (1d / 3));
        return result;
    }

    private static uint Channel(double p, double q, double t)
    {
        t = t < 0 ? t + 1 : t > 1 ? t - 1 : t;
        double value = t < 1d / 6 ? p + ((q - p) * 6 * t) : t < 0.5 ? q : t < 2d / 3 ? p + ((q - p) * ((2d / 3) - t) * 6) : p;
        return (uint)Math.Round(Math.Clamp(value, 0, 1) * 255);
    }

    /// <summary>The alpha of a colour function's fourth part, opaque when it has none or it cannot be read.</summary>
    private static uint Alpha(string[] parts)
    {
        if (parts.Length < 4)
        {
            return 0xFF000000;
        }

        string part = parts[3];
        double? alpha = part.EndsWith('%') ? Number(part[..^1]) / 100 : Number(part);
        return (uint)Math.Round(Math.Clamp(alpha ?? 1, 0, 1) * 255) << 24;
    }

    private static double? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value) ? value : null;
}
