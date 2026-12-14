using System.Xml.Linq;
using Ag1.Desktop.Presentation.Design;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// The surface ladder of the depth research (research notes, 2.1, 2.2 and 2.6): Graphite's values are the
/// research's exactly, the shared brushes start at them, every theme derives its own without touching contract 9's tokens, and every
/// text the ladder carries reaches 4.5:1.
/// </summary>
public sealed class ThemeSurfacesTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Graphites_ladder_is_the_Cursor_set_value_for_value()
    {
        ThemeSurfaces graphite = ThemeSurfaces.Of(ThemeTokens.Graphite);

        // Sampled from the owner's Cursor screenshot (2026-12-03): chrome #101010, page #141414, raised #1f1f1f, selected #232323, a
        // button #262626, edges #2c2c2c, hairlines #262626, Settings' panels #1c1c1c.
        Assert.Equal(("#101010", "#141414", "#1f1f1f", "#232323", "#2c2c2c"), (ThemeTokens.Graphite.Sidebar, ThemeTokens.Graphite.Background, ThemeTokens.Graphite.Card, ThemeTokens.Graphite.Accent, ThemeTokens.Graphite.Border));
        Assert.Equal(("#1c1c1c", "#202020", "#262626", "#2e2e2e"), (graphite.RowHover, graphite.RowPressed, graphite.Control, graphite.ControlHover));
        Assert.Equal(("#262626", "#2c2c2c", "#3a3a3a", "#5c5c5c", "#a6a6a6"), (graphite.FaintBorder, graphite.ControlBorder, graphite.ControlBorderHover, graphite.FieldBorderHover, graphite.Focus));
        Assert.Equal(("#1a1a1a", "#00ffffff", "#0fffffff", "#0affffff", "#d6d6d6"), (graphite.ControlDisabled, graphite.Highlight, graphite.QuietHover, graphite.QuietPressed, graphite.PrimaryPressed));

        // The panel a shade under the raised surfaces, and the switch's one colour (read by eye from the screenshot).
        Assert.Equal(("#1c1c1c", "#2f7de1"), (graphite.Panel, graphite.SwitchOn));
    }

    [Fact]
    public void Every_grey_of_Graphite_is_neutral()
    {
        ThemeShades shades = ThemeShades.Of(ThemeTokens.Graphite);
        string[] greys =
        [
            .. ThemeTokens.Graphite.ByResourceKey().Where(static pair => pair.Key is not ("Ag1DestructiveColor" or "Ag1LinkColor" or "Ag1PlanAccentColor")).Select(static pair => pair.Value),
            .. ThemeSurfaces.Graphite.ByBrush().Where(static pair => !string.Equals(pair.Key, "SwitchOn", StringComparison.Ordinal)).Select(static pair => pair.Value),
            shades.Subtle, shades.Soft, shades.StrongBorder, shades.Disabled, shades.Hover, shades.Pressed, shades.Selection, shades.PrimaryHover,
        ];

        // A grey has three equal channels: no blue or violet tint anywhere (the owner: "cleaner and less playful").
        Assert.All(greys, static grey => Assert.True(string.Equals(grey[^6..^4], grey[^4..^2], StringComparison.Ordinal) && string.Equals(grey[^4..^2], grey[^2..], StringComparison.Ordinal), grey + " is tinted"));
    }

    [Fact]
    public void The_shared_brushes_start_at_Graphites_ladder_and_the_applier_sets_every_one()
    {
        XDocument brushes = XDocument.Load(RepositoryPaths.Source("Ag1.Desktop", "Themes", "Brushes.xaml"));
        Dictionary<string, string> colours = brushes.Root!.Elements()
            .Where(static element => (string?)element.Attribute("Color") is { } colour && colour.StartsWith('#'))
            .ToDictionary(static element => (string)element.Attribute(Xaml + "Key")!, static element => ((string)element.Attribute("Color")!).ToLowerInvariant(), StringComparer.Ordinal);

        foreach ((string key, string value) in ThemeSurfaces.Graphite.ByBrush())
        {
            Assert.True(colours.TryGetValue("Ag1" + key + "Brush", out string? shown), "Brushes.xaml has no Ag1" + key + "Brush");
            Assert.Equal(value, shown);
        }

        string applier = File.ReadAllText(RepositoryPaths.Source("Ag1.Desktop", "Theming", "ThemeApplier.cs"));
        Assert.Contains("ThemeSurfaces.Of(", applier, StringComparison.Ordinal);
        Assert.All(ThemeSurfaces.Graphite.ByBrush(), pair => Assert.Contains("(\"" + pair.Key + "\",", applier, StringComparison.Ordinal));
    }

    [Fact]
    public void No_colour_is_written_outside_the_theme_files()
    {
        // The themes' own dictionaries, the shared brushes, the system accent's neutral steps, and the token records: every other XAML or
        // C# file of the desktop names a brush, never a colour (2026-12-03: "remove every tinted grey left in XAML or code").
        string[] allowed = ["Graphite.xaml", "Tokyo.xaml", "Light.xaml", "Brushes.xaml", "Controls.xaml"];
        var written = new List<string>();
        foreach (string file in Directory.GetFiles(RepositoryPaths.Source("Ag1.Desktop"), "*.*", SearchOption.AllDirectories)
            .Where(static path => (path.EndsWith(".xaml", StringComparison.Ordinal) || path.EndsWith(".cs", StringComparison.Ordinal))
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            if (allowed.Contains(Path.GetFileName(file), StringComparer.Ordinal))
            {
                continue;
            }

            string[] lines = File.ReadAllLines(file);
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index].Trim();
                bool comment = line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("<!--", StringComparison.Ordinal) || line.StartsWith('*');
                if (!comment && (System.Text.RegularExpressions.Regex.IsMatch(line, "[\"'>]#[0-9a-fA-F]{6,8}[\"'<]", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)) || line.Contains("Color.FromArgb(0x", StringComparison.Ordinal)))
                {
                    written.Add(Path.GetFileName(file) + ":" + (index + 1) + ": " + line);
                }
            }
        }

        Assert.Empty(written);
    }

    [Fact]
    public void Every_text_the_ladder_carries_reaches_four_and_a_half_to_one_in_every_theme()
    {
        foreach (ThemeTokens theme in ThemeTokens.All)
        {
            ThemeSurfaces surfaces = ThemeSurfaces.Of(theme);
            Assert.All(surfaces.TextPairs(theme, ThemeShades.Of(theme)), pair => Assert.True(Contrast.Ratio(pair.Text, pair.Surface) >= Contrast.Minimum, $"{theme.Name}, {pair.Use}: {Contrast.Ratio(pair.Text, pair.Surface):F2}:1"));
        }
    }

    [Fact]
    public void A_switch_that_cannot_be_used_keeps_a_mark_of_three_to_one_against_its_panel_in_every_theme()
    {
        // The disabled switch draws its edge and its knob in the subtle text colour (Choices.xaml): it was the faint border on the
        // control-disabled fill, under 1.2:1 on Graphite's panel, so the switch all but vanished (the craft audit of 2026-12-11).
        XDocument choices = XDocument.Load(RepositoryPaths.Source("Ag1.Desktop", "Themes", "Choices.xaml"));
        XElement disabled = choices.Descendants().Single(static element => string.Equals(element.Name.LocalName, "VisualState", StringComparison.Ordinal)
            && string.Equals((string?)element.Attribute(Xaml + "Name"), "Disabled", StringComparison.Ordinal)
            && element.Ancestors().Any(static style => string.Equals((string?)style.Attribute(Xaml + "Key"), "Ag1Switch", StringComparison.Ordinal)));
        Dictionary<string, string> set = disabled.Descendants().Where(static element => string.Equals(element.Name.LocalName, "Setter", StringComparison.Ordinal)).ToDictionary(static setter => (string)setter.Attribute("Target")!, static setter => (string)setter.Attribute("Value")!, StringComparer.Ordinal);
        foreach (string mark in new[] { "Track.BorderBrush", "OnTrack.BorderBrush", "KnobVeil.Background" })
        {
            Assert.Equal("{StaticResource Ag1SubtleForegroundBrush}", set[mark]);
        }

        foreach (ThemeTokens theme in ThemeTokens.All)
        {
            double ratio = Contrast.Ratio(ThemeShades.Of(theme).Subtle, ThemeSurfaces.Of(theme).Panel);
            Assert.True(ratio >= 3, $"{theme.Name}: a disabled switch's mark is {ratio:F2}:1 on a Settings panel");
        }
    }

    [Fact]
    public void Controls_rise_above_the_page_and_fields_sink_below_it_in_the_dark_themes()
    {
        foreach (ThemeTokens theme in ThemeTokens.All.Where(static theme => Contrast.Luminance(theme.Background) < 0.5))
        {
            ThemeSurfaces surfaces = ThemeSurfaces.Of(theme);
            double page = Contrast.Luminance(theme.Background);
            Assert.True(Contrast.Luminance(theme.Sidebar) < page, theme.Name + ": the well is below the page");
            Assert.True(Contrast.Luminance(surfaces.RowHover) > page, theme.Name + ": a hovered row rises");
            Assert.True(Contrast.Luminance(surfaces.Control) > Contrast.Luminance(surfaces.RowPressed), theme.Name + ": a control at rest stands above a pressed one");
            Assert.True(Contrast.Luminance(surfaces.ControlHover) > Contrast.Luminance(surfaces.Control), theme.Name + ": hover lifts a control");
        }
    }
}
