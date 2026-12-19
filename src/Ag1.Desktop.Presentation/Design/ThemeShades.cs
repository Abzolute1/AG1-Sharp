using System.Globalization;

namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// The shades the v11 design draws with beyond contract 9's sixteen tokens (the owner's approval of 2026-12-02), each derived
/// from one theme's tokens so that the tokens themselves never change (Graphite's are the Cursor set's own, 2026-12-03): a third, quieter text level; a text level between the
/// foreground and the secondary text; a stronger hairline for fields; a disabled text; the hover and pressed overlays of a
/// quiet control; the text selection; and the two counts of a diff, the only colour the design allows. Every value is
/// <c>#rrggbb</c>, or <c>#aarrggbb</c> for an overlay.
/// </summary>
/// <param name="Subtle">Meta text and labels: as far from the secondary text towards the background as 4.5:1 allows.</param>
/// <param name="Soft">Text a step under the foreground: halfway between it and the secondary text.</param>
/// <param name="StrongBorder">A field's or a sheet's hairline, a step above the border.</param>
/// <param name="Disabled">The text of a control that cannot be used now.</param>
/// <param name="Hover">The overlay of a quiet control under the pointer.</param>
/// <param name="Pressed">The overlay of a quiet control while pressed.</param>
/// <param name="Selection">The background of selected text.</param>
/// <param name="PrimaryHover">The primary button under the pointer.</param>
/// <param name="Added">A diff's count of added lines.</param>
/// <param name="Removed">A diff's count of removed lines.</param>
/// <param name="Warning">A caution that is not an error, such as the approval card's outside-content line: an amber, never red (2026-12-13).</param>
public sealed record ThemeShades(
    string Subtle,
    string Soft,
    string StrongBorder,
    string Disabled,
    string Hover,
    string Pressed,
    string Selection,
    string PrimaryHover,
    string Added,
    string Removed,
    string Warning)
{
    /// <summary>The warning amber of the dark themes, 8:1 on Graphite's card and 7:1 on Tokyo's.</summary>
    public const string DarkWarning = "#e0ad5a";

    /// <summary>The warning amber of the light theme, 5.9:1 on its card.</summary>
    public const string LightWarning = "#8a5a00";

    /// <summary>
    /// Graphite's shades, the neutral set of the owner's Cursor screenshot (2026-12-03): the tertiary text #8a8a8a, the unselected nav
    /// words #d2d2d2, a field's hairline #333333, a neutral selection, the primary a step brighter under the pointer.
    /// </summary>
    public static ThemeShades Graphite { get; } = new(
        Subtle: "#8a8a8a",
        Soft: "#d2d2d2",
        StrongBorder: "#333333",
        Disabled: "#646464",
        Hover: "#0fededed",
        Pressed: "#1aededed",
        Selection: "#464646",
        PrimaryHover: "#f6f6f6",
        Added: "#6cc28f",
        Removed: ThemeTokens.Graphite.Destructive,
        Warning: DarkWarning);

    /// <summary>The shades of <paramref name="theme"/>.</summary>
    public static ThemeShades Of(ThemeTokens theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        if (ReferenceEquals(theme, ThemeTokens.Graphite))
        {
            return Graphite;
        }

        bool light = Contrast.Luminance(theme.Background) > 0.5;
        string[] surfaces = [theme.Background, theme.Sidebar, theme.Card];
        string subtle = theme.MutedForeground;
        for (double towards = 0.02; towards <= 0.3; towards += 0.02)
        {
            string candidate = Mix(theme.MutedForeground, theme.Background, towards);
            if (surfaces.Any(surface => Contrast.Ratio(candidate, surface) < Contrast.Minimum))
            {
                break;
            }

            subtle = candidate;
        }

        return new ThemeShades(
            Subtle: subtle,
            Soft: Mix(theme.Foreground, theme.MutedForeground, 0.5),
            StrongBorder: Mix(theme.Border, theme.Foreground, light ? 0.12 : 0.09),
            Disabled: Mix(theme.MutedForeground, theme.Background, 0.45),
            Hover: Alpha(theme.Foreground, light ? 0x0d : 0x0f),
            Pressed: Alpha(theme.Foreground, light ? 0x17 : 0x1a),
            Selection: Mix(theme.Primary, theme.Background, light ? 0.72 : 0.6),
            PrimaryHover: Mix(theme.Primary, theme.Foreground, light ? 0.18 : 0.3),
            Added: light ? "#246c40" : "#6cc28f",
            Removed: theme.Destructive,
            Warning: light ? LightWarning : DarkWarning);
    }

    /// <summary>The text-on-surface pairs these shades are used in, each of which must reach 4.5:1 like the tokens' own.</summary>
    public IReadOnlyList<(string Text, string Surface, string Use)> TextPairs(ThemeTokens theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return
        [
            (Subtle, theme.Background, "meta text"),
            (Subtle, theme.Sidebar, "meta sidebar text"),
            (Subtle, theme.Card, "meta card text"),
            (Soft, theme.Sidebar, "a sidebar row"),
            (Soft, theme.Card, "soft card text"),
            (Added, theme.Background, "added lines"),
            (Added, theme.Card, "added lines on a card"),
            (Removed, theme.Background, "removed lines"),
            (Warning, theme.Background, "a warning"),
            (Warning, theme.Card, "a warning on a card"),
            (Warning, theme.Popover, "a warning on a sheet"),
            (theme.Foreground, Selection, "selected text"),
            (theme.OnPrimary, PrimaryHover, "the primary button under the pointer"),
        ];
    }

    /// <summary><paramref name="from"/> moved <paramref name="towards"/> of the way to <paramref name="to"/>, in sRGB.</summary>
    public static string Mix(string from, string to, double towards)
    {
        int a = Parse(from);
        int b = Parse(to);
        int Channel(int shift) => (int)Math.Round(((a >> shift) & 0xff) + ((((b >> shift) & 0xff) - ((a >> shift) & 0xff)) * towards));
        return string.Create(CultureInfo.InvariantCulture, $"#{Channel(16):x2}{Channel(8):x2}{Channel(0):x2}");
    }

    private static string Alpha(string colour, int alpha) => string.Create(CultureInfo.InvariantCulture, $"#{alpha:x2}{colour[1..]}");

    private static int Parse(string colour) =>
        colour is { Length: 7 } && colour[0] == '#' && int.TryParse(colour.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)
            ? rgb
            : throw new FormatException($"'{colour}' is not a colour of the form #rrggbb.");
}
