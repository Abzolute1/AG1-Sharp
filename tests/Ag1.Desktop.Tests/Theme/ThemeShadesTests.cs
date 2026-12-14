using Ag1.Desktop.Presentation.Design;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// The shades v11 draws with beyond contract 9's tokens (the owner's approval of 2026-12-02): derived from each theme's tokens,
/// never written over them, and every text pair they make reaches 4.5:1 in every theme, as the tokens' own do.
/// </summary>
public sealed class ThemeShadesTests
{
    [Fact]
    public void Every_text_pair_the_shades_make_reaches_four_and_a_half_to_one_in_every_theme()
    {
        foreach (ThemeTokens theme in ThemeTokens.All)
        {
            ThemeShades shades = ThemeShades.Of(theme);
            Assert.All(shades.TextPairs(theme), pair => Assert.True(Contrast.Ratio(pair.Text, pair.Surface) >= Contrast.Minimum, $"{theme.Name}, {pair.Use}: {Contrast.Ratio(pair.Text, pair.Surface):F2}:1"));
        }
    }

    [Fact]
    public void The_warning_is_an_amber_apart_from_the_destructive_red_and_readable_on_the_card_in_every_theme()
    {
        foreach (ThemeTokens theme in ThemeTokens.All)
        {
            ThemeShades shades = ThemeShades.Of(theme);
            Assert.NotEqual(theme.Destructive, shades.Warning, StringComparer.OrdinalIgnoreCase);
            Assert.True(Contrast.Ratio(shades.Warning, theme.Card) >= Contrast.Minimum, $"{theme.Name}: {Contrast.Ratio(shades.Warning, theme.Card):F2}:1");
        }

        Assert.Equal((ThemeShades.DarkWarning, ThemeShades.LightWarning), (ThemeShades.Of(ThemeTokens.Graphite).Warning, ThemeShades.Of(ThemeTokens.Light).Warning));
    }

    [Fact]
    public void Graphites_shades_are_the_Cursor_set_and_the_derived_ones_are_as_quiet_as_contrast_allows()
    {
        ThemeShades graphite = ThemeShades.Of(ThemeTokens.Graphite);

        // The owner's Cursor screenshot (2026-12-03): tertiary text #8a8a8a, unselected nav words #d2d2d2.
        Assert.Equal(("#8a8a8a", "#d2d2d2", "#333333"), (graphite.Subtle, graphite.Soft, graphite.StrongBorder));
        Assert.Equal(("#0fededed", "#1aededed"), (graphite.Hover, graphite.Pressed));
        Assert.Equal(("#6cc28f", ThemeTokens.Graphite.Destructive), (graphite.Added, graphite.Removed));

        // The quiet red and green of a diff stay readable on the new greys: the page, the raised surface and the code surface.
        foreach (string surface in new[] { ThemeTokens.Graphite.Background, ThemeTokens.Graphite.Card, ThemeTokens.Graphite.CodeSurface })
        {
            Assert.True(Contrast.Ratio(graphite.Added, surface) >= Contrast.Minimum, "added on " + surface);
            Assert.True(Contrast.Ratio(graphite.Removed, surface) >= Contrast.Minimum, "removed on " + surface);
        }

        // The tertiary text is as quiet as the raised surface allows: a step quieter would fall under 4.5:1 there.
        Assert.True(Contrast.Ratio(graphite.Subtle, ThemeTokens.Graphite.Card) >= Contrast.Minimum);
        Assert.True(Contrast.Ratio(ThemeShades.Mix(graphite.Subtle, ThemeTokens.Graphite.Card, 0.1), ThemeTokens.Graphite.Card) < Contrast.Minimum);

        // Light's secondary text is already at the edge, so its quiet text is the secondary text itself.
        Assert.Equal(ThemeTokens.Light.MutedForeground, ThemeShades.Of(ThemeTokens.Light).Subtle);
    }

    [Fact]
    public void Mixing_moves_each_channel_the_share_of_the_way()
    {
        Assert.Equal("#808080", ThemeShades.Mix("#000000", "#ffffff", 0.5));
        Assert.Equal("#000000", ThemeShades.Mix("#000000", "#ffffff", 0));
        Assert.Equal("#ffffff", ThemeShades.Mix("#000000", "#ffffff", 1));
        Assert.Throws<FormatException>(() => ThemeShades.Mix("#fff", "#000000", 0.5));
    }
}
