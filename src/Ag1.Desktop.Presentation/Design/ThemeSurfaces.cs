namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// The surface ladder, borders and control states of the depth research (research notes, sections 2.1,
/// 2.2 and 2.6): fields sit below the page and controls above it, so depth runs both ways without a shadow. Graphite's values are the
/// research's exactly; Tokyo's and Light's are derived from their own tokens by the same steps of the page towards the foreground,
/// so the sixteen tokens of contract 9 never change. Every value is <c>#rrggbb</c>, or <c>#aarrggbb</c> for an overlay.
/// </summary>
/// <param name="RowHover">A list or nav row under the pointer (ΔL +.028 on the page).</param>
/// <param name="RowPressed">A row, or a control, while pressed (ΔL +.054).</param>
/// <param name="Control">A control at rest, a selected row and a popover (ΔL +.070).</param>
/// <param name="ControlHover">A control, or a menu row, under the pointer (ΔL +.099).</param>
/// <param name="ControlDisabled">A control that cannot be used now; also the fill of a row opened in place.</param>
/// <param name="FaintBorder">Section rules and the separators between like items in a list.</param>
/// <param name="ControlBorder">A secondary button's and a segmented frame's edge at rest.</param>
/// <param name="ControlBorderHover">The same edge under the pointer; also a field's edge at rest.</param>
/// <param name="FieldBorderHover">A field's edge under the pointer; also the "·" between words of a muted line.</param>
/// <param name="Focus">A field's edge while it has focus, and the keyboard's focus ring.</param>
/// <param name="Highlight">The 1 px light along a raised control's top edge.</param>
/// <param name="QuietHover">A quiet control's overlay under the pointer.</param>
/// <param name="QuietPressed">A quiet control's overlay while pressed: between rest and hover.</param>
/// <param name="PrimaryPressed">The primary button while pressed.</param>
/// <param name="Panel">A group of rows in Settings: a soft borderless panel a shade under the raised surfaces (2026-12-03).</param>
/// <param name="SwitchOn">A switch's track when it is on: the one colour of the controls, a single token the owner can change.</param>
/// <remarks>No state has a colour of its own: a state is said in words (the owner's "no green dots", 2026-11-24).</remarks>
public sealed record ThemeSurfaces(
    string RowHover,
    string RowPressed,
    string Control,
    string ControlHover,
    string ControlDisabled,
    string FaintBorder,
    string ControlBorder,
    string ControlBorderHover,
    string FieldBorderHover,
    string Focus,
    string Highlight,
    string QuietHover,
    string QuietPressed,
    string PrimaryPressed,
    string Panel,
    string SwitchOn)
{
    /// <summary>
    /// Graphite's ladder, the neutral greys of the owner's Cursor screenshot (2026-12-03): a hovered row #1c1c1c, a button #262626 and a
    /// step lighter under the pointer, hairlines #262626, edges #2c2c2c, Settings' panels #1c1c1c and the switch's blue. No top light:
    /// Cursor's controls are flat.
    /// </summary>
    public static ThemeSurfaces Graphite { get; } = new(
        RowHover: "#1c1c1c",
        RowPressed: "#202020",
        Control: "#262626",
        ControlHover: "#2e2e2e",
        ControlDisabled: "#1a1a1a",
        FaintBorder: "#262626",
        ControlBorder: "#2c2c2c",
        ControlBorderHover: "#3a3a3a",
        FieldBorderHover: "#5c5c5c",
        Focus: "#a6a6a6",
        Highlight: "#00ffffff",
        QuietHover: "#0fffffff",
        QuietPressed: "#0affffff",
        PrimaryPressed: "#d6d6d6",
        Panel: "#1c1c1c",
        SwitchOn: "#2f7de1");

    /// <summary>The ladder of <paramref name="theme"/>.</summary>
    public static ThemeSurfaces Of(ThemeTokens theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        if (ReferenceEquals(theme, ThemeTokens.Graphite))
        {
            return Graphite;
        }

        bool light = Contrast.Luminance(theme.Background) > 0.5;
        string Step(double towards) => ThemeShades.Mix(theme.Background, theme.Foreground, towards);
        return new ThemeSurfaces(
            RowHover: Step(0.028),
            RowPressed: Step(0.057),
            Control: light ? theme.Popover : Step(0.074),
            ControlHover: Step(light ? 0.04 : 0.106),
            ControlDisabled: Step(0.019),
            FaintBorder: Step(light ? 0.07 : 0.074),
            ControlBorder: Step(light ? 0.16 : 0.148),
            ControlBorderHover: Step(light ? 0.24 : 0.2),
            FieldBorderHover: Step(light ? 0.36 : 0.296),
            Focus: theme.Primary,
            Highlight: light ? "#00ffffff" : "#0dffffff",
            QuietHover: light ? "#0d000000" : "#0fffffff",
            QuietPressed: light ? "#08000000" : "#0affffff",
            // Away from the text on it, so the words keep their contrast: between rest and hover.
            PrimaryPressed: ThemeShades.Mix(theme.Primary, theme.Foreground, 0.1),
            Panel: light ? theme.Card : Step(0.04),
            SwitchOn: theme.Primary);
    }

    /// <summary>The ladder as the shared brushes' keys, without their <c>Ag1</c> and <c>Brush</c>, each with its value.</summary>
    public IReadOnlyList<(string Key, string Value)> ByBrush() =>
    [
        ("RowHover", RowHover), ("RowPressed", RowPressed), ("Control", Control), ("ControlHover", ControlHover),
        ("ControlDisabled", ControlDisabled), ("FaintBorder", FaintBorder), ("ControlBorder", ControlBorder),
        ("ControlBorderHover", ControlBorderHover), ("FieldBorderHover", FieldBorderHover), ("Focus", Focus), ("Highlight", Highlight),
        ("QuietHover", QuietHover), ("QuietPressed", QuietPressed), ("PrimaryPressed", PrimaryPressed), ("Panel", Panel), ("SwitchOn", SwitchOn),
    ];

    /// <summary>The text-on-surface pairs the ladder makes, each of which must reach 4.5:1 like the tokens' own (D7).</summary>
    public IReadOnlyList<(string Text, string Surface, string Use)> TextPairs(ThemeTokens theme, ThemeShades shades)
    {
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(shades);
        return
        [
            (theme.Foreground, Control, "a secondary button"),
            (theme.Foreground, ControlHover, "a secondary button under the pointer"),
            (theme.MutedForeground, Control, "secondary text on a raised fill"),
            (theme.MutedForeground, ControlHover, "a menu row's secondary text under the pointer"),
            (shades.Subtle, RowHover, "meta text on a row under the pointer"),
            (shades.Subtle, ControlDisabled, "meta text on a row opened in place"),
            (theme.OnPrimary, PrimaryPressed, "the primary button while pressed"),
            (theme.Foreground, theme.Sidebar, "a field's text"),
            (theme.Foreground, Panel, "a Settings row's name"),
            (theme.MutedForeground, Panel, "a Settings row's muted line"),
            (shades.Subtle, Panel, "a group's quiet text in Settings"),
        ];
    }
}
