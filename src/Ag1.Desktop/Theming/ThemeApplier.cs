using Ag1.Desktop.Presentation.Design;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;
using Color = Windows.UI.Color;

namespace Ag1.Desktop.Theming;

/// <summary>
/// Puts a theme's colours into the shared brushes (plan revision 70, C5). Graphite, Tokyo and Light come from their
/// dictionaries, which hold contract 9's values; System follows Windows; under a Windows contrast theme every brush takes
/// the system's colour for its role and no token colour is used (contract 9 (d)).
/// </summary>
internal sealed class ThemeApplier : IDisposable
{
    private static readonly string[] Tokens =
    [
        "Background", "Foreground", "Sidebar", "Card", "Popover", "Muted", "Accent", "MutedForeground", "Border", "Primary",
        "OnPrimary", "Ring", "Destructive", "CodeSurface", "Link", "PlanAccent",
    ];

    private readonly ResourceDictionary _resources;
    private readonly FrameworkElement _root;
    private readonly UISettings _settings = new();
    private readonly AccessibilitySettings _accessibility = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _queue;
    private ThemeChoice _choice;

    public ThemeApplier(ResourceDictionary resources, FrameworkElement root, ThemeChoice choice)
    {
        _resources = resources;
        _root = root;
        _choice = choice;
        _queue = root.DispatcherQueue;
        // Windows raises this one when a contrast theme is turned on or off as well as when its colours change; the
        // contrast event itself cannot be subscribed to outside an app container (0x80070490).
        _settings.ColorValuesChanged += OnSystemChanged;
        _settings.AnimationsEnabledChanged += OnMotionChanged;
        Apply();
    }

    /// <summary>Raised after every application of a theme, so that what is drawn outside the resources follows (C32).</summary>
    public event EventHandler? Changed;

    /// <summary>The theme in force after System and a contrast theme are resolved: Graphite, Tokyo, Light or HighContrast.</summary>
    public string Applied { get; private set; } = "Graphite";

    /// <summary>A role's colour as applied now, for example <c>Foreground</c> or <c>Sidebar</c>.</summary>
    public Color ColorOf(string token) => Brush(token).Color;

    /// <summary>Applies another choice.</summary>
    public void Choose(ThemeChoice choice)
    {
        _choice = choice;
        Apply();
    }

    public void Dispose()
    {
        _settings.ColorValuesChanged -= OnSystemChanged;
        _settings.AnimationsEnabledChanged -= OnMotionChanged;
    }

    private void OnMotionChanged(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs args) =>
        _queue.TryEnqueue(Motion.NotifyChanged);

    private void OnSystemChanged(object sender, object args) => _queue.TryEnqueue(Apply);

    private void Apply()
    {
        if (_accessibility.HighContrast)
        {
            ApplyHighContrast();
            return;
        }

        string name = _choice switch
        {
            ThemeChoice.Tokyo => "Tokyo",
            ThemeChoice.Light => "Light",
            ThemeChoice.System => WindowsIsDark() ? "Graphite" : "Light",
            _ => "Graphite",
        };
        var palette = new ResourceDictionary { Source = new Uri("ms-appx:///Themes/" + name + ".xaml") };
        foreach (string token in Tokens)
        {
            Brush(token).Color = (Color)palette["Ag1" + token + "Color"];
        }

        // The shades v11 draws with beyond the tokens, derived from this theme's tokens.
        ThemeShades shades = ThemeShades.Of(ThemeTokens.All.Single(theme => string.Equals(theme.Name, name, StringComparison.Ordinal)));
        foreach ((string shade, string value) in ShadesOf(shades))
        {
            Brush(shade).Color = Parse(value);
        }

        // The surface ladder of the depth research, Graphite's exactly, the others' derived from their tokens.
        foreach ((string surface, string value) in ThemeSurfaces.Of(ThemeTokens.All.Single(theme => string.Equals(theme.Name, name, StringComparison.Ordinal))).ByBrush())
        {
            Brush(surface).Color = Parse(value);
        }

        _root.RequestedTheme = string.Equals(name, "Light", StringComparison.Ordinal) ? ElementTheme.Light : ElementTheme.Dark;
        Applied = name;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Each role's system colour; the built-in controls follow the contrast theme by themselves.</summary>
    private void ApplyHighContrast()
    {
        Color window = _settings.UIElementColor(UIElementType.Window);
        Color text = _settings.UIElementColor(UIElementType.WindowText);
        Color highlight = _settings.UIElementColor(UIElementType.Highlight);
        Color highlightText = _settings.UIElementColor(UIElementType.HighlightText);
        Color buttonFace = _settings.UIElementColor(UIElementType.ButtonFace);
        Color hotlight = _settings.UIElementColor(UIElementType.Hotlight);
        (string Token, Color Value)[] roles =
        [
            ("Background", window), ("Foreground", text), ("Sidebar", window), ("Card", window), ("Popover", window),
            ("Muted", buttonFace), ("Accent", highlight), ("MutedForeground", text), ("Border", text), ("Primary", highlight),
            ("OnPrimary", highlightText), ("Ring", highlight), ("Destructive", text), ("CodeSurface", window), ("Link", hotlight),
            ("PlanAccent", text),
        ];
        foreach ((string token, Color value) in roles)
        {
            Brush(token).Color = value;
        }

        // The shades take the system's colours too: text is text, a hairline is text, a hover or a selection the highlight.
        (string Shade, Color Value)[] shades =
        [
            ("SubtleForeground", text), ("SoftForeground", text), ("StrongBorder", text), ("DisabledForeground", _settings.UIElementColor(UIElementType.GrayText)),
            ("Hover", highlight), ("Pressed", highlight), ("Selection", highlight), ("PrimaryHover", highlight), ("Added", text), ("Removed", text), ("Warning", text),
        ];
        foreach ((string shade, Color value) in shades)
        {
            Brush(shade).Color = value;
        }

        // The ladder: surfaces are the window's or the button face's, edges and focus are text or the highlight, dots are text.
        Color transparent = Color.FromArgb(0, 0, 0, 0);
        (string Surface, Color Value)[] ladder =
        [
            ("RowHover", highlight), ("RowPressed", highlight), ("Control", buttonFace), ("ControlHover", highlight), ("ControlDisabled", window),
            ("FaintBorder", text), ("ControlBorder", text), ("ControlBorderHover", highlight), ("FieldBorderHover", highlight), ("Focus", highlight),
            ("Highlight", transparent), ("QuietHover", highlight), ("QuietPressed", highlight), ("PrimaryPressed", highlight),
            ("Panel", window), ("SwitchOn", highlight), ("Composer", window), ("ComposerBorder", text),
        ];
        foreach ((string surface, Color value) in ladder)
        {
            Brush(surface).Color = value;
        }

        _root.RequestedTheme = ElementTheme.Default;
        Applied = "HighContrast";
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool WindowsIsDark()
    {
        Color background = _settings.GetColorValue(UIColorType.Background);
        return (background.R * 299) + (background.G * 587) + (background.B * 114) < 128_000;
    }

    private SolidColorBrush Brush(string token) => (SolidColorBrush)_resources["Ag1" + token + "Brush"];

    private static (string Shade, string Value)[] ShadesOf(ThemeShades shades) =>
    [
        ("SubtleForeground", shades.Subtle), ("SoftForeground", shades.Soft), ("StrongBorder", shades.StrongBorder), ("DisabledForeground", shades.Disabled),
        ("Hover", shades.Hover), ("Pressed", shades.Pressed), ("Selection", shades.Selection), ("PrimaryHover", shades.PrimaryHover),
        ("Added", shades.Added), ("Removed", shades.Removed), ("Warning", shades.Warning),
    ];

    /// <summary>A <c>#rrggbb</c> or <c>#aarrggbb</c> value as a colour.</summary>
    private static Color Parse(string value)
    {
        uint argb = uint.Parse(value.AsSpan(1), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture);
        if (value.Length == 7)
        {
            argb |= 0xff000000;
        }

        return Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }
}
