using Ag1.Desktop.Presentation.Design;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// Settings → Appearance (2026-12-03: "I need to be able to customize the UI myself, font size and overall sizes"): every setting is kept
/// in the display preferences, one line each, read back, held in its range, and stated as the window applies it.
/// </summary>
public sealed class AppearanceTests : IDisposable
{
    private readonly string _folder = TestManifest.CreateFolder("ag1s-desktop-");

    public void Dispose() => TestManifest.DeleteFolder(_folder);

    [Fact]
    public void The_defaults_are_the_designs_own_and_leave_the_file_as_it_was()
    {
        Appearance look = Appearance.Default;

        Assert.Equal((100, 15, 13, Density.Comfortable, "Geist", "Geist Mono", false, ConversationWidth.Standard, false), (look.InterfaceScale, look.TextSize, look.CodeSize, look.Density, look.InterfaceFont, look.CodeFont, look.Ligatures, look.Width, look.ReduceMotion));
        Assert.Equal((1d, 760d), (look.ScaleFactor, look.ColumnWidth));

        string file = DisplayPreferences.FileIn(_folder);
        DisplayPreferences.Load(file).Notifications = false;
        Assert.DoesNotContain("ui.scale", File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_setting_is_saved_and_read_back_one_line_each()
    {
        string file = DisplayPreferences.FileIn(_folder);
        var chosen = new Appearance(125, 18, 15, Density.Compact, "Cascadia Code", "Consolas", Ligatures: true, ConversationWidth.Wide, ReduceMotion: true);

        DisplayPreferences.Load(file).Appearance = chosen;

        Assert.Equal(chosen, DisplayPreferences.Load(file).Appearance);
        string kept = File.ReadAllText(file);
        Assert.Contains("ui.scale=125\ntext.size=18\ncode.size=15\ndensity=Compact\nfont.ui=Cascadia Code\nfont.code=Consolas\ncode.ligatures=True\nconversation.width=Wide\nmotion.reduced=True\n", kept, StringComparison.Ordinal);

        // Back to the defaults: the lines go, and so does every change.
        DisplayPreferences.Load(file).Appearance = Appearance.Default;
        Assert.Equal(Appearance.Default, DisplayPreferences.Load(file).Appearance);
        Assert.DoesNotContain("ui.scale", File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact]
    public void A_value_set_out_of_its_range_is_brought_into_it_before_it_is_kept()
    {
        DisplayPreferences preferences = DisplayPreferences.InMemory();

        preferences.Appearance = Appearance.Default with { InterfaceScale = 300, TextSize = 2, CodeSize = 40, InterfaceFont = "  ", CodeFont = "Evil, Font#x", Density = (Density)9, Width = (ConversationWidth)9 };

        Assert.Equal((150, 12, 18, "Geist", "Geist Mono", Density.Comfortable, ConversationWidth.Standard), (preferences.Appearance.InterfaceScale, preferences.Appearance.TextSize, preferences.Appearance.CodeSize, preferences.Appearance.InterfaceFont, preferences.Appearance.CodeFont, preferences.Appearance.Density, preferences.Appearance.Width));
        Assert.Equal((80, 85, 100, 150), (Appearance.ClampScale(10), Appearance.ClampScale(83), Appearance.ClampScale(102), Appearance.ClampScale(149)));
        Assert.Equal(15, Appearance.Scales.Count);
        Assert.Equal((80, 150), (Appearance.Scales[0], Appearance.Scales[^1]));
        Assert.All(Appearance.Scales, static step => Assert.Equal(0, step % Appearance.ScaleStep));
    }

    [Fact]
    public void A_hand_edited_file_is_read_in_range_and_a_line_that_cannot_be_read_is_left_out()
    {
        string file = DisplayPreferences.FileIn(_folder);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "theme=Graphite\nui.scale=500\ntext.size=nine\ncode.size=8\ndensity=Huge\nfont.ui=Segoe UI\nconversation.width=Full\ncode.ligatures=maybe\nmotion.reduced=True\nunknown=1\n");

        Appearance read = DisplayPreferences.Load(file).Appearance;

        Assert.Equal((150, 15, 11, Density.Comfortable, "Segoe UI", ConversationWidth.Full, false, true), (read.InterfaceScale, read.TextSize, read.CodeSize, read.Density, read.InterfaceFont, read.Width, read.Ligatures, read.ReduceMotion));
        Assert.True(double.IsPositiveInfinity(read.ColumnWidth));
    }

    [Fact]
    public void The_window_is_told_each_change_and_the_choices_read_as_the_board_writes_them()
    {
        DisplayPreferences preferences = DisplayPreferences.InMemory();
        var told = new List<string?>();
        preferences.PropertyChanged += (_, args) => told.Add(args.PropertyName);

        preferences.Appearance = preferences.Appearance with { TextSize = 16 };
        preferences.Appearance = preferences.Appearance with { TextSize = 16 };

        Assert.Equal([nameof(DisplayPreferences.Appearance)], told);
        Assert.Equal(1.25, (Appearance.Default with { InterfaceScale = 125 }).ScaleFactor);
        Assert.Equal(
            ["Narrow, 640 px", "Standard, 760 px", "Wide, 920 px", "Full width"],
            Enum.GetValues<ConversationWidth>().Select(Appearance.WordsOf),
            StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(Density.Compact, 26, 28, 52, 8)]
    [InlineData(Density.Comfortable, 30, 32, 60, 12)]
    [InlineData(Density.Roomy, 34, 36, 68, 16)]
    public void Each_density_sets_rows_on_the_spacing_scale(Density density, double row, double menu, double tall, double padding)
    {
        DensitySizes sizes = DensitySizes.Of(density);

        Assert.Equal((row, menu, tall, padding), (sizes.RowHeight, sizes.MenuRowHeight, sizes.TallRowHeight, sizes.RowPadding));
        Assert.True(Scales.IsSpacing(sizes.RowPadding));
    }

    [Fact]
    public void The_fonts_offered_are_the_bundled_ones_then_those_installed_and_a_font_that_went_falls_back()
    {
        IReadOnlyList<string> installed = FontChoices.Families(
        [
            "Arial (TrueType)", "Arial Bold (TrueType)", "Arial Bold Italic (TrueType)", "Cascadia Code Regular (TrueType)", "Cascadia Code SemiBold (TrueType)",
            "Cambria & Cambria Math (TrueType)", "Courier 10,12,15", "Small Fonts (VGA res)", "Segoe UI Variable (TrueType)", "Geist (OpenType)",
        ]);

        Assert.Equal(["Arial", "Cambria", "Cambria Math", "Cascadia Code", "Geist", "Segoe UI Variable"], installed, StringComparer.Ordinal);
        Assert.Equal(["Geist", "Arial", "Cambria", "Cambria Math", "Cascadia Code", "Segoe UI Variable"], FontChoices.Interface(installed, "Geist"), StringComparer.Ordinal);
        Assert.Equal("Geist Mono", FontChoices.Code(installed, "Gone Mono")[0]);
        Assert.Equal("Gone Mono", FontChoices.Code(installed, "Gone Mono")[^1]);

        Assert.Equal("Cascadia Code", FontChoices.Resolve("Cascadia Code", "Geist Mono", installed));
        Assert.Equal("Geist Mono", FontChoices.Resolve("Gone Mono", "Geist Mono", installed));
        Assert.Equal("Geist", FontChoices.Resolve("Geist", "Geist", []));
    }
}
