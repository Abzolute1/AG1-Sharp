using System.Globalization;

namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// Where the window was when it was last left (D6): its restored bounds in physical pixels, which is what Windows places a
/// window by, and whether it was maximised. A place is only a wish: the window checks it against the displays it finds and
/// falls back to its default when the place would put it off every screen.
/// </summary>
/// <param name="X">The left edge, in physical pixels of the virtual screen.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The restored width, in physical pixels.</param>
/// <param name="Height">The restored height.</param>
/// <param name="Maximized">Whether the window was maximised.</param>
public sealed record WindowPlace(int X, int Y, int Width, int Height, bool Maximized)
{
    /// <summary>The smallest a kept window may be; a smaller one in the preferences is ignored.</summary>
    public const int MinimumSide = 320;

    /// <summary>The largest a kept window may be, or how far off the origin it may lie; anything beyond is ignored.</summary>
    public const int Limit = 32_000;

    /// <summary>The window's size at first, in effective pixels (v11).</summary>
    public static (double Width, double Height) Default { get; } = (1280, 800);

    /// <summary>Whether this place could be a real window's.</summary>
    public bool IsKeepable =>
        Width is >= MinimumSide and <= Limit && Height is >= MinimumSide and <= Limit && Math.Abs(X) <= Limit && Math.Abs(Y) <= Limit;

    /// <summary>The place as its preferences line keeps it: <c>x,y,width,height,maximized</c>.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y},{Width},{Height},{Maximized}");

    /// <summary>The place a preferences line keeps, or null when it is not one or could not be a real window's.</summary>
    public static WindowPlace? Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string[] parts = value.Split(',');
        if (parts.Length != 5
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y)
            || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int width)
            || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int height)
            || !bool.TryParse(parts[4], out bool maximized))
        {
            return null;
        }

        var place = new WindowPlace(x, y, width, height, maximized);
        return place.IsKeepable ? place : null;
    }

    /// <summary>
    /// The window's first size in physical pixels at <paramref name="scale"/>, held to a work area of
    /// <paramref name="areaWidth"/> by <paramref name="areaHeight"/> physical pixels, and its offset that centres it there.
    /// </summary>
    public static (int X, int Y, int Width, int Height) Centred(double scale, int areaWidth, int areaHeight)
    {
        int width = Math.Min((int)Math.Round(Default.Width * scale), areaWidth);
        int height = Math.Min((int)Math.Round(Default.Height * scale), areaHeight);
        return ((areaWidth - width) / 2, (areaHeight - height) / 2, width, height);
    }

    /// <summary>
    /// Whether a window at this place shows enough of itself, its top bar most of all, on a work area at
    /// (<paramref name="left"/>, <paramref name="top"/>) of <paramref name="width"/> by <paramref name="height"/>: at least
    /// 160 by 40 physical pixels of its top edge lie on it.
    /// </summary>
    public bool ShowsOn(int left, int top, int width, int height)
    {
        int overlapWidth = Math.Min(X + Width, left + width) - Math.Max(X, left);
        bool topVisible = Y >= top - 8 && Y + 40 <= top + height;
        return overlapWidth >= 160 && topVisible;
    }
}
