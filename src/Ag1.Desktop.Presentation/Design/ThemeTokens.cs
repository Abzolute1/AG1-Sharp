namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// One theme's colour tokens, exactly as design spec P6.4 contract 9's table gives them. The XAML theme dictionaries
/// hold the same values, and a test reads both and the plan's table (AC-6.11). Each value is <c>#rrggbb</c>.
/// </summary>
/// <param name="Name">The theme's name: Graphite, Tokyo or Light.</param>
/// <param name="Background">The window background.</param>
/// <param name="Foreground">Text on the background.</param>
/// <param name="Sidebar">The sidebar's background.</param>
/// <param name="Card">A card's background.</param>
/// <param name="Popover">A popover's or menu's background.</param>
/// <param name="Muted">A muted surface, such as the user's message bubble.</param>
/// <param name="Accent">A hovered or selected row.</param>
/// <param name="MutedForeground">Secondary text.</param>
/// <param name="Border">Borders and rules.</param>
/// <param name="Primary">The primary button's background.</param>
/// <param name="OnPrimary">Text on the primary button.</param>
/// <param name="Ring">The focus ring.</param>
/// <param name="Destructive">Destructive actions and errors.</param>
/// <param name="CodeSurface">The background of code.</param>
/// <param name="Link">Links.</param>
/// <param name="PlanAccent">The plan-mode accent: borders and glyphs only, never text.</param>
public sealed record ThemeTokens(
    string Name,
    string Background,
    string Foreground,
    string Sidebar,
    string Card,
    string Popover,
    string Muted,
    string Accent,
    string MutedForeground,
    string Border,
    string Primary,
    string OnPrimary,
    string Ring,
    string Destructive,
    string CodeSurface,
    string Link,
    string PlanAccent)
{
    /// <summary>The plan-mode accent of every theme.</summary>
    public const string PlanModeAccent = "#52b8ac";

    /// <summary>
    /// Graphite, the dark default: since 2026-12-03 the neutral greys the owner asked for from their Cursor screenshot ("cleaner and
    /// less playful"): the chrome #101010, the page #141414, raised surfaces #1f1f1f, a selected row #232323, borders #2c2c2c, body text
    /// #ededed and secondary #a6a6a6. No grey carries a tint.
    /// </summary>
    public static ThemeTokens Graphite { get; } = new(
        "Graphite", "#141414", "#ededed", "#101010", "#1f1f1f", "#1f1f1f", "#232323", "#232323", "#a6a6a6", "#2c2c2c",
        "#ededed", "#141414", "#a6a6a6", "#ef8e92", "#181818", "#78a9f0", PlanModeAccent);

    /// <summary>Tokyo, a blue dark theme; its on-primary is the plan's 4.9:1 correction of AG1's white.</summary>
    public static ThemeTokens Tokyo { get; } = new(
        "Tokyo", "#1a1f35", "#e6e9f5", "#171b2e", "#242a46", "#2a3051", "#343d60", "#2e385b", "#bac6e2", "#384363",
        "#7285dc", "#171b2e", "#7fa0dd", "#e898ac", "#171c30", "#7fa0dd", PlanModeAccent);

    /// <summary>Light uses warm greys for large surfaces and a darker ink for secondary text.</summary>
    public static ThemeTokens Light { get; } = new(
        "Light", "#eeede9", "#282a2c", "#e3e2dd", "#f6f5f1", "#f9f8f4", "#e2e2dd", "#e2e2dd", "#636461", "#d4d3cd",
        "#414756", "#ffffff", "#536697", "#9e3042", "#e6e5e0", "#365392", PlanModeAccent);

    /// <summary>The three themes, in the table's order.</summary>
    public static IReadOnlyList<ThemeTokens> All { get; } = [Graphite, Tokyo, Light];

    /// <summary>Every token by the resource key the XAML dictionaries give it, for example <c>Ag1BackgroundColor</c>.</summary>
    public IReadOnlyList<(string Key, string Value)> ByResourceKey() =>
    [
        ("Ag1BackgroundColor", Background),
        ("Ag1ForegroundColor", Foreground),
        ("Ag1SidebarColor", Sidebar),
        ("Ag1CardColor", Card),
        ("Ag1PopoverColor", Popover),
        ("Ag1MutedColor", Muted),
        ("Ag1AccentColor", Accent),
        ("Ag1MutedForegroundColor", MutedForeground),
        ("Ag1BorderColor", Border),
        ("Ag1PrimaryColor", Primary),
        ("Ag1OnPrimaryColor", OnPrimary),
        ("Ag1RingColor", Ring),
        ("Ag1DestructiveColor", Destructive),
        ("Ag1CodeSurfaceColor", CodeSurface),
        ("Ag1LinkColor", Link),
        ("Ag1PlanAccentColor", PlanAccent),
    ];

    /// <summary>
    /// The text-on-surface pairs the controls use, each of which must reach 4.5:1 (contract 9 (d)). The plan-mode accent
    /// is left out: it is never text.
    /// </summary>
    public IReadOnlyList<(string Text, string Surface, string Use)> TextPairs() =>
    [
        (Foreground, Background, "body text"),
        (Foreground, Sidebar, "sidebar text"),
        (Foreground, Card, "card text"),
        (Foreground, Popover, "menu text"),
        (Foreground, Muted, "the user's message"),
        (Foreground, Accent, "a selected row"),
        (Foreground, CodeSurface, "code"),
        (MutedForeground, Background, "secondary text"),
        (MutedForeground, Sidebar, "secondary sidebar text"),
        (MutedForeground, Card, "secondary card text"),
        (OnPrimary, Primary, "the primary button"),
        (Destructive, Background, "an error"),
        (Destructive, Card, "an error on a card"),
        (Link, Background, "a link"),
    ];
}
