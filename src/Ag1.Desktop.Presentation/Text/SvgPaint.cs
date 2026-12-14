using System.Runtime.InteropServices;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>A fill or a stroke of a drawing's text.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Color">Its colour as 0xAARRGGBB when it is one.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct SvgPaint(SvgPaintKind Kind, uint Color)
{
    /// <summary>No paint.</summary>
    public static SvgPaint None { get; } = new(SvgPaintKind.None, 0);

    /// <summary>The paint of one colour.</summary>
    public static SvgPaint Of(uint color) => new(SvgPaintKind.Color, color);

    /// <summary>
    /// The paint <paramref name="text"/> says: <c>none</c>, <c>currentColor</c>, a colour, or <c>url(#id)</c> with an optional
    /// fallback, a gradient standing for the colour <paramref name="gradient"/> gives it (its first stop); null when it says
    /// nothing that can be read, or <c>inherit</c>, so the paint is inherited.
    /// </summary>
    public static SvgPaint? Parse(string? text, Func<string, uint?> gradient)
    {
        string value = (text ?? string.Empty).Trim();
        if (value.Length == 0 || value.Equals("inherit", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return None;
        }

        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase))
        {
            return new SvgPaint(SvgPaintKind.Current, 0);
        }

        if (!value.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            return SvgColor.Parse(value) is { } color ? Of(color) : null;
        }

        int close = value.IndexOf(')', StringComparison.Ordinal);
        string reference = close < 0 ? string.Empty : value[4..close].Trim().Trim('"', '\'').Trim();
        if (reference.StartsWith('#') && gradient(reference[1..]) is { } stop)
        {
            return Of(stop);
        }

        string fallback = close < 0 ? string.Empty : value[(close + 1)..].Trim();
        return fallback.Length > 0 && Parse(fallback, gradient) is { Kind: not SvgPaintKind.Unknown } given ? given : new SvgPaint(SvgPaintKind.Unknown, 0);
    }
}
