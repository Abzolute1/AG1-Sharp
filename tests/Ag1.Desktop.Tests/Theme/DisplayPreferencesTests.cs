using Ag1.Desktop.Presentation.Design;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// The display preferences of slice 1 (plan revision 70, C3): the theme is kept per user in one file, a missing or
/// unreadable file gives Graphite, and a value the desktop does not know is ignored.
/// </summary>
public sealed class DisplayPreferencesTests : IDisposable
{
    private readonly string _folder = TestManifest.CreateFolder("ag1s-desktop-");

    public void Dispose() => TestManifest.DeleteFolder(_folder);

    [Fact]
    public void The_local_image_port_round_trips_and_only_a_loopback_port_number_is_accepted()
    {
        string file = DisplayPreferences.FileIn(_folder);
        DisplayPreferences preferences = DisplayPreferences.Load(file);
        Assert.Equal(7860, preferences.ImagePort);
        preferences.ImagePort = 54123;
        Assert.Equal(54123, DisplayPreferences.Load(file).ImagePort);
        foreach (string value in new[] { "1023", "65536", "http://other.example", "54123/anything" })
        {
            File.WriteAllText(file, "images.port=" + value);
            Assert.Equal(7860, DisplayPreferences.Load(file).ImagePort);
        }
    }

    [Fact]
    public void Chat_greetings_are_optional_and_remembered()
    {
        string file = DisplayPreferences.FileIn(_folder);
        DisplayPreferences preferences = DisplayPreferences.Load(file);
        Assert.False(preferences.VaryGreetings);
        preferences.VaryGreetings = true;
        Assert.True(DisplayPreferences.Load(file).VaryGreetings);
        preferences.VaryGreetings = false;
        Assert.False(DisplayPreferences.Load(file).VaryGreetings);
    }

    [Fact]
    public void A_failed_save_is_reported_and_a_retry_persists_the_preference()
    {
        string file = DisplayPreferences.FileIn(_folder);
        DisplayPreferences preferences = DisplayPreferences.Load(file);
        Directory.CreateDirectory(file);
        preferences.HideFromCapture = true;
        Assert.True(preferences.SaveFailed);
        Directory.Delete(file);
        preferences.PanelOpen = true;
        Assert.False(preferences.SaveFailed);
        Assert.True(DisplayPreferences.Load(file).HideFromCapture);
    }

    [Fact]
    public void A_chosen_theme_is_kept_and_read_back()
    {
        string file = DisplayPreferences.FileIn(_folder);

        DisplayPreferences.Load(file).Theme = ThemeChoice.Tokyo;

        Assert.Equal(ThemeChoice.Tokyo, DisplayPreferences.Load(file).Theme);
        Assert.Equal("theme=Tokyo\npanel.width=288\npanel.open=False\npanel.overview=True\nnotifications=True\nsidebar.open=True\n", File.ReadAllText(file));
        Assert.Equal(Path.Combine(_folder, "desktop", "preferences.txt"), file);
    }

    [Fact]
    public void The_window_is_in_screenshots_unless_the_user_hid_it_and_the_choice_is_kept()
    {
        string file = DisplayPreferences.FileIn(_folder);
        DisplayPreferences fresh = DisplayPreferences.Load(file);
        Assert.False(fresh.HideFromCapture);

        fresh.HideFromCapture = true;

        Assert.True(DisplayPreferences.Load(file).HideFromCapture);
        Assert.EndsWith("capture.hidden=True\n", File.ReadAllText(file), StringComparison.Ordinal);

        DisplayPreferences.Load(file).HideFromCapture = false;

        Assert.False(DisplayPreferences.Load(file).HideFromCapture);
        Assert.DoesNotContain("capture.hidden", File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("theme=Neon\n")]
    [InlineData("theme=7\n")]
    [InlineData("colour=Tokyo\n")]
    [InlineData("theme=tokyo\n")]
    public void A_missing_file_or_a_value_it_does_not_know_gives_Graphite(string? content)
    {
        string file = DisplayPreferences.FileIn(_folder);
        if (content is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }

        Assert.Equal(ThemeChoice.Graphite, DisplayPreferences.Load(file).Theme);
    }

    [Fact]
    public void The_window_place_and_the_sidebar_are_kept_and_read_back_and_an_impossible_place_is_ignored()
    {
        // v11, D6: the window's restored bounds in physical pixels and whether it was maximised; the sidebar's state.
        string file = DisplayPreferences.FileIn(_folder);
        DisplayPreferences kept = DisplayPreferences.Load(file);
        Assert.Equal((true, (WindowPlace?)null), (kept.SidebarOpen, kept.Window));

        kept.SidebarOpen = false;
        kept.Window = new WindowPlace(-1_910, 40, 1_600, 1_000, Maximized: true);
        DisplayPreferences read = DisplayPreferences.Load(file);
        Assert.Equal((false, new WindowPlace(-1_910, 40, 1_600, 1_000, Maximized: true)), (read.SidebarOpen, read.Window));
        Assert.EndsWith("sidebar.open=False\nwindow=-1910,40,1600,1000,True\n", File.ReadAllText(file), StringComparison.Ordinal);

        Assert.All(
            ["window=1,2,3", "window=0,0,100,100,False", "window=0,0,1600,1000,maybe", "window=99999,0,1600,1000,False", "window=0,0,1600,40000,False"],
            line =>
            {
                File.WriteAllText(file, line + "\n");
                Assert.Null(DisplayPreferences.Load(file).Window);
            });
    }

    [Fact]
    public void The_first_window_is_1280_by_800_effective_pixels_at_the_displays_scale_held_to_the_work_area_and_centred()
    {
        Assert.Equal((320, 200, 1_600, 1_000), WindowPlace.Centred(1.25, 2_240, 1_400));
        Assert.Equal((0, 0, 1_280, 720), WindowPlace.Centred(1.0, 1_280, 720));
        Assert.Equal((0, 140, 1_920, 1_200), WindowPlace.Centred(1.5, 1_920, 1_480));
    }

    [Fact]
    public void A_kept_place_is_used_only_where_its_top_bar_shows_on_a_display()
    {
        var place = new WindowPlace(100, 50, 1_600, 1_000, Maximized: false);

        Assert.True(place.ShowsOn(0, 0, 2_560, 1_400));
        Assert.False(place.ShowsOn(2_560, 0, 2_560, 1_400));
        Assert.False((place with { Y = -200 }).ShowsOn(0, 0, 2_560, 1_400));
        Assert.False((place with { X = 2_500 }).ShowsOn(0, 0, 2_560, 1_400));
        Assert.True((place with { X = -1_400 }).ShowsOn(0, 0, 2_560, 1_400));
    }

    [Fact]
    public void Preferences_kept_nowhere_write_no_file()
    {
        DisplayPreferences preferences = DisplayPreferences.InMemory();

        preferences.Theme = ThemeChoice.Light;

        Assert.Equal(ThemeChoice.Light, preferences.Theme);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }
}
