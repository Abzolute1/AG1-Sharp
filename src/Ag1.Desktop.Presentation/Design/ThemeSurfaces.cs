namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// Shared surfaces for controls, navigation and settings. Tokyo and Light derive their own steps from the theme tokens.
/// Values are <c>#rrggbb</c> or <c>#aarrggbb</c> for an overlay.
/// </summary>
/// <param name="RowHover">A list or navigation row under the pointer.</param>
/// <param name="RowPressed">A row or control while pressed.</param>
/// <param name="Control">A control at rest.</param>
/// <param name="ControlHover">A control or menu row under the pointer.</param>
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
/// <param name="Composer">The editable message surface above the conversation and project strip.</param>
/// <param name="ComposerBorder">The single edge around the composer.</param>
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
    string Composer,
    string ComposerBorder,
    string Panel,
    string SwitchOn)
{
    /// <summary>
    /// Graphite separates rows with a fine rule and gives fields their own stronger outline.
    /// </summary>
    public static ThemeSurfaces Graphite { get; } = new(
        RowHover: "#272727",
        RowPressed: "#222222",
        Control: "#262626",
        ControlHover: "#333333",
        ControlDisabled: "#202020",
        FaintBorder: "#2b2b2b",
        ControlBorder: "#383838",
        ControlBorderHover: "#505050",
        FieldBorderHover: "#626262",
        Focus: "#a6a6a6",
        Highlight: "#00ffffff",
        QuietHover: "#0fffffff",
        QuietPressed: "#0affffff",
        PrimaryPressed: "#d6d6d6",
        Composer: "#363636",
        ComposerBorder: "#424242",
        Panel: "#212121",
        SwitchOn: "#1484ef");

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
            Composer: light ? theme.Popover : Step(0.096),
            ComposerBorder: light ? theme.Border : Step(0.18),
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
        ("Composer", Composer), ("ComposerBorder", ComposerBorder),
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
            (theme.Foreground, Composer, "the message draft"),
            (theme.MutedForeground, Composer, "model effort and message placeholder"),
            (theme.OnPrimary, theme.MutedForeground, "inactive send arrow"),
            (shades.Warning, Composer, "full access"),
            (theme.Foreground, Panel, "a Settings row's name"),
            (theme.MutedForeground, Panel, "a Settings row's muted line"),
            (shades.Subtle, Panel, "a group's quiet text in Settings"),
        ];
    }
}
