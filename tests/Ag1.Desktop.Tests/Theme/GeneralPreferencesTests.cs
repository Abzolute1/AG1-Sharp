using System.Globalization;
using Ag1.Desktop.Presentation.Design;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.Tests.Theme;

/// <summary>
/// Settings → General's own preferences (2026-12-03): the language of dates and numbers, one of a few or Windows' own, and the folder new
/// sessions start in, each kept one line each, read back, and a value that is not one of them left out.
/// </summary>
public sealed class GeneralPreferencesTests : IDisposable
{
    private readonly string _folder = TestManifest.CreateFolder("ag1s-desktop-");

    public void Dispose() => TestManifest.DeleteFolder(_folder);

    [Fact]
    public void The_language_of_dates_and_the_folder_of_new_sessions_are_kept_and_read_back()
    {
        string file = DisplayPreferences.FileIn(_folder);
        DisplayPreferences fresh = DisplayPreferences.Load(file);
        Assert.Equal((string.Empty, string.Empty), (fresh.Culture, fresh.NewSessionFolder));

        fresh.Culture = "nb-NO";
        fresh.NewSessionFolder = "wsp_01J9";

        DisplayPreferences read = DisplayPreferences.Load(file);
        Assert.Equal(("nb-NO", "wsp_01J9"), (read.Culture, read.NewSessionFolder));
        Assert.Contains("culture=nb-NO\nsessions.folder=wsp_01J9\n", File.ReadAllText(file), StringComparison.Ordinal);

        read.Culture = string.Empty;
        Assert.DoesNotContain("culture=", File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact]
    public void A_language_not_offered_or_a_folder_id_that_could_not_be_one_is_left_out()
    {
        string file = DisplayPreferences.FileIn(_folder);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "culture=xx-YY\nsessions.folder=..\\..\\Windows\n");

        DisplayPreferences read = DisplayPreferences.Load(file);

        Assert.Equal((string.Empty, string.Empty), (read.Culture, read.NewSessionFolder));
    }

    [Fact]
    public void The_languages_offered_are_named_cultures_and_the_sample_writes_a_date_a_time_and_a_number()
    {
        // The tests run with invariant globalization, the desktop without: the names are checked here, the cultures there.
        Assert.Equal((string.Empty, "As Windows is set"), Cultures.All[0]);
        Assert.All(Cultures.All.Skip(1), static choice => Assert.Matches("^[a-z]{2}-[A-Z]{2}$", choice.Name));
        Assert.True(Cultures.Offered("nb-NO") && Cultures.Offered(string.Empty) && !Cultures.Offered("xx-YY"));
        Assert.Null(Cultures.Of(string.Empty));
        Assert.Null(Cultures.Of("xx-YY"));

        var at = new DateTimeOffset(2026, 12, 3, 13, 20, 0, TimeSpan.Zero);
        Assert.Equal("12/03/2026, 13:20 · 1,234.5", Cultures.Sample(CultureInfo.InvariantCulture, at));
    }
}
