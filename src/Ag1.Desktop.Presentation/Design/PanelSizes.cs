namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// The session panel's width rules (plan revision 87, design notes C32; v11): 288 px at first, the
/// design's column of label and value rows; never narrower than 256 px nor wider than 45% of the window; closed when dragged
/// narrower than 150 px.
/// </summary>
public static class PanelSizes
{
    /// <summary>The width at first, and after a double-click on the handle.</summary>
    public const double Default = 288;

    /// <summary>The narrowest the open panel may be.</summary>
    public const double Minimum = 256;

    /// <summary>The widest the panel may be, as a share of the window.</summary>
    public const double MaximumShare = 0.45;

    /// <summary>A drag that leaves the panel narrower than this closes it.</summary>
    public const double CloseBelow = 150;

    /// <summary>The widest a kept width may be; a larger one in the preferences file is ignored.</summary>
    public const double MaximumKept = 4_000;

    /// <summary>The widest the panel may be beside a window <paramref name="windowWidth"/> wide, never under the minimum.</summary>
    public static double Maximum(double windowWidth) => Math.Max(Minimum, windowWidth * MaximumShare);

    /// <summary>The width a drag to <paramref name="requested"/> gives, or null when the drag closes the panel.</summary>
    public static double? Drag(double requested, double windowWidth) =>
        requested < CloseBelow ? null : Math.Clamp(requested, Minimum, Maximum(windowWidth));

    /// <summary>The width to show a kept <paramref name="kept"/> at, in a window <paramref name="windowWidth"/> wide.</summary>
    public static double Shown(double kept, double windowWidth) => Math.Clamp(kept, Minimum, Maximum(windowWidth));

    /// <summary>Whether <paramref name="width"/> may be kept and read back.</summary>
    public static bool IsKeepable(double width) => double.IsFinite(width) && width >= Minimum && width <= MaximumKept;
}
