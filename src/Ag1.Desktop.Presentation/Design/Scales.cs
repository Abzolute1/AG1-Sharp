namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// The spacing, radius and type scales of contract 9's improvements (a) to (c) as v11 squares them (the owner's approval of
/// 2026-12-02), and the layout's measures. A static scan of the desktop's XAML holds every literal to them (AC-6.11).
/// </summary>
public static class Scales
{
    /// <summary>The spacing unit: every margin, padding and gap is a multiple of it.</summary>
    public const int SpacingUnit = 4;

    /// <summary>
    /// The radii of v11's softer scale (stage D, from the picker and settings mockups the owner preferred): 4 for inline code and
    /// small chips; 6 for rows, icon buttons and blocks; 8 for buttons and fields; 10 for the composer, sheets, menus and the palette.
    /// </summary>
    public static IReadOnlyList<int> Radii { get; } = [4, 6, 8, 10];

    /// <summary>The switch's radii, round by design: 9 for its 18 px track and 7 for its 14 px knob (stage D: "a normal rounded switch").</summary>
    public static IReadOnlyList<int> SwitchRadii { get; } = [7, 9];

    /// <summary>
    /// The type sizes, in pixels: 11 px uppercase labels, 12 px meta and help, 13 px interface, 14 px names, labels and lead text, 15 px
    /// reading text, 16 px section headings, 17 px titles of the session view, 24 px page titles (the depth research's ramp, section 2.4).
    /// </summary>
    public static IReadOnlyList<int> TypeSizes { get; } = [11, 12, 13, 14, 15, 16, 17, 24];

    /// <summary>The sidebar's width.</summary>
    public const int SidebarWidth = 256;

    /// <summary>The top bar's height.</summary>
    public const int HeaderHeight = 40;

    /// <summary>The reading column's width.</summary>
    public const int ReadingWidth = 760;

    /// <summary>The composer's width: the reading column's own.</summary>
    public const int ComposerWidth = 760;

    /// <summary>The session panel's width at first.</summary>
    public const int DrawerWidth = 288;

    /// <summary>Below this window width the details drawer overlays the conversation (batch C5).</summary>
    public const int OverlayDrawerBelow = 1_100;

    /// <summary>Below this window width the sidebar folds behind a toggle (batch C5).</summary>
    public const int FoldSidebarBelow = 760;

    /// <summary>Whether a spacing value is on the scale: zero or a positive multiple of the unit.</summary>
    public static bool IsSpacing(double value) => value >= 0 && value % SpacingUnit == 0;

    /// <summary>Whether a corner radius is on the scale; zero means square and is allowed.</summary>
    public static bool IsRadius(double value) => value == 0 || (Radii.Contains((int)value) || SwitchRadii.Contains((int)value)) && value % 1 == 0;

    /// <summary>Whether a font size is on the scale.</summary>
    public static bool IsTypeSize(double value) => value % 1 == 0 && TypeSizes.Contains((int)value);
}
