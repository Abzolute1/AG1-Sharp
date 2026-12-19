using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ag1.Desktop.Presentation.Design;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// AC-6.11's colours (P6.4 contract 9; plan revision 70, C5): the token table (<c>fixtures/theme/tokens.md</c>), the token record and each theme's XAML
/// dictionary hold exactly the same values; every text and surface pair the controls use reaches 4.5:1 in every theme.
/// </summary>
public sealed partial class ThemeTokenTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Light_keeps_large_surfaces_off_white_and_secondary_text_legible()
    {
        ThemeTokens theme = ThemeTokens.Light;
        ThemeSurfaces surfaces = ThemeSurfaces.Of(theme);
        Assert.InRange(Contrast.Luminance(theme.Background), 0.8, 0.88);
        foreach (string surface in new[] { theme.Sidebar, theme.Background, theme.Card, theme.CodeSurface, theme.Muted, theme.Popover, surfaces.Panel, surfaces.Control })
        {
            Assert.True(Contrast.Luminance(surface) < 0.95, surface);
            Assert.True(Contrast.Ratio(theme.MutedForeground, surface) >= Contrast.Minimum, surface);
        }
    }

    [Fact]
    public void The_active_settings_row_stands_out_from_the_sidebar_in_each_theme()
    {
        foreach (ThemeTokens theme in ThemeTokens.All)
        {
            Assert.True(Contrast.Ratio(theme.Accent, theme.Sidebar) >= 1.18, theme.Name);
            Assert.True(Contrast.Ratio(theme.Foreground, theme.Accent) >= Contrast.Minimum, theme.Name);
            Assert.True(Contrast.Ratio(theme.MutedForeground, theme.Accent) >= Contrast.Minimum, theme.Name);
        }
    }

    [Fact]
    public void The_token_record_holds_exactly_the_token_table()
    {
        Dictionary<string, string[]> table = TokenTable();

        foreach ((ThemeTokens theme, int column) in ThemeTokens.All.Select(static (theme, index) => (theme, index)))
        {
            foreach ((string key, string value) in theme.ByResourceKey())
            {
                Assert.True(table.TryGetValue(key, out string[]? row), $"{key} is not in the token table");
                Assert.Equal(row[column], value);
            }
        }

        Assert.Equal(16, table.Count);
    }

    [Theory]
    [InlineData("Graphite")]
    [InlineData("Tokyo")]
    [InlineData("Light")]
    public void Each_themes_dictionary_holds_exactly_its_tokens_and_nothing_else(string name)
    {
        ThemeTokens tokens = ThemeTokens.All.Single(theme => string.Equals(theme.Name, name, StringComparison.Ordinal));
        XDocument dictionary = XDocument.Load(RepositoryPaths.Source("Ag1.Desktop", "Themes", name + ".xaml"));

        Dictionary<string, string> colours = dictionary.Root!.Elements().ToDictionary(static element => (string)element.Attribute(Xaml + "Key")!, static element => element.Value.Trim().ToLowerInvariant(), StringComparer.Ordinal);

        Assert.All(dictionary.Root.Elements(), static element => Assert.Equal("Color", element.Name.LocalName));
        Assert.Equal(tokens.ByResourceKey().ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal), colours);
    }

    [Fact]
    public void Every_text_and_surface_pair_reaches_four_and_a_half_to_one_in_every_theme()
    {
        foreach (ThemeTokens theme in ThemeTokens.All)
        {
            Assert.All(theme.TextPairs(), pair => Assert.True(Contrast.Ratio(pair.Text, pair.Surface) >= Contrast.Minimum, $"{theme.Name}, {pair.Use}: {Contrast.Ratio(pair.Text, pair.Surface):F2}:1"));
        }
    }

    [Fact]
    public void The_pairs_checked_are_every_text_on_every_surface_the_controls_use()
    {
        string[] uses = [.. ThemeTokens.Graphite.TextPairs().Select(static pair => pair.Use)];

        Assert.Equal(
            ["body text", "sidebar text", "card text", "menu text", "the user's message", "a selected row", "code", "secondary text", "secondary sidebar text", "secondary card text", "the primary button", "an error", "an error on a card", "a link"],
            uses,
            StringComparer.Ordinal);
        Assert.Contains((ThemeTokens.Tokyo.OnPrimary, ThemeTokens.Tokyo.Primary, "the primary button"), ThemeTokens.Tokyo.TextPairs());
    }

    [Fact]
    public void The_contrast_ratio_is_the_WCAG_one()
    {
        Assert.Equal(21.0, Contrast.Ratio("#000000", "#ffffff"), precision: 6);
        Assert.Equal(1.0, Contrast.Ratio("#7285dc", "#7285dc"), precision: 6);
        Assert.Equal(Contrast.Ratio("#171b2e", "#7285dc"), Contrast.Ratio("#7285dc", "#171b2e"), precision: 9);
        Assert.InRange(Contrast.Ratio("#ffffff", "#7285dc"), 3.4, 3.6);
        Assert.Equal(0.051269, Contrast.Luminance("#404040"), precision: 5);
        Assert.Equal(0.003035, Contrast.Luminance("#0a0a0a"), precision: 5);
        Assert.Equal(4.5, Contrast.Minimum);
        Assert.Throws<FormatException>(() => Contrast.Ratio("#fff", "#000000"));
        Assert.Throws<FormatException>(() => Contrast.Ratio("#gggggg", "#000000"));
    }

    /// <summary>Contract 9's table, read from <c>fixtures/theme/tokens.md</c>: each token's resource key and its Graphite, Tokyo and Light values.</summary>
    private static Dictionary<string, string[]> TokenTable()
    {
        string plan = File.ReadAllText(RepositoryPaths.Fixture("theme", "tokens.md"));
        int start = plan.IndexOf("| Token | Graphite (dark, default) | Tokyo | Light |", StringComparison.Ordinal);
        Assert.True(start > 0, "contract 9's table is not in the fixture");
        var table = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (string line in plan[start..].Split('\n').Skip(2).TakeWhile(static line => line.StartsWith('|')))
        {
            string[] cells = line.Split('|', StringSplitOptions.TrimEntries)[1..^1];
            string[] names = [.. cells[0].Split('/', StringSplitOptions.TrimEntries).Select(Key)];
            string[][] values = [.. cells[1..].Select(static cell => Colour().Matches(cell).Select(static match => match.Value).ToArray())];
            if (values[1].Length == 0)
            {
                values = [values[0], values[0], values[0]];
            }

            for (int name = 0; name < names.Length; name++)
            {
                table[names[name]] = [.. values.Select(column => column.Length >= names.Length ? column[name] : column[0])];
            }
        }

        return table;
    }

    private static string Key(string token) => token switch
    {
        "background" => "Ag1BackgroundColor",
        "foreground" => "Ag1ForegroundColor",
        "sidebar" => "Ag1SidebarColor",
        "card" => "Ag1CardColor",
        "popover" => "Ag1PopoverColor",
        "muted" => "Ag1MutedColor",
        "accent" => "Ag1AccentColor",
        "muted-foreground" => "Ag1MutedForegroundColor",
        "border" => "Ag1BorderColor",
        "primary" => "Ag1PrimaryColor",
        "on-primary" => "Ag1OnPrimaryColor",
        "ring (focus)" => "Ag1RingColor",
        "destructive" => "Ag1DestructiveColor",
        "code surface" => "Ag1CodeSurfaceColor",
        "link" => "Ag1LinkColor",
        "plan-mode accent" => "Ag1PlanAccentColor",
        _ => throw new InvalidOperationException($"The token table names a token '{token}' the desktop does not know."),
    };

    [GeneratedRegex("#[0-9a-f]{6}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Colour();
}
