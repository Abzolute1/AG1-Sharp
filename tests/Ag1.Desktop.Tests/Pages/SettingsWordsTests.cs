using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// The words and figures Settings shows: sizes, speeds and times left as LocalModels-v11 writes them; a provider's own address read
/// before anything is sent; the providers' grouping of Settings-v11; the areas and topics another view opens Settings at.
/// </summary>
public sealed class SettingsWordsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_the_same_server_requires_confirmation_and_a_stale_confirmation_cannot_retarget_a_key()
    {
        var providers = new ProvidersViewModel(new SampleProviderDirectory(), new InlineUi());
        providers.Show([new ProviderInfo("server-test", "Example", ProviderSupport.Ready, true, ["a"])
            { NeedsAddress = true, ServerUrl = new Uri("https://example.com/A/v1/") }]);
        Assert.Equal("server-test", providers.ServerAt("https://EXAMPLE.com/A/v1")?.Id);
        Assert.Null(providers.ServerAt("https://example.com/a/v1"));
        Assert.Null(providers.ServerAt("https://example.com/B/v1"));
        Assert.False(await providers.SaveAddressAsync("https://example.com/A/v1", string.Empty, Ct));
        Assert.False(await providers.SaveAddressAsync("https://example.com/B/v1", string.Empty, "server-test", Ct));
        Assert.Contains("server changed", providers.AddressNote, StringComparison.Ordinal);
    }

    [Fact]
    public void Sizes_speeds_and_times_left_read_as_the_board_writes_them()
    {
        Assert.Equal(("21.4 GB", "780 MB", "512 KB", "900 bytes"), (Measures.Size(21_400_000_000), Measures.Size(780_000_000), Measures.Size(512_000), Measures.Size(900)));
        Assert.Equal(("3.12 of 7.40 GB", "120 of 598 MB", "3.1 GB so far"), (Measures.Of(3_120_000_000, 7_400_000_000), Measures.Of(120_000_000, 598_000_000), Measures.Of(3_100_000_000, null)));
        Assert.Equal(("42%", string.Empty, "100%"), (Measures.Percent(3_120_000_000, 7_400_000_000), Measures.Percent(1, null), Measures.Percent(9, 8)));
        Assert.Equal(("41.8 MB/s", "820 KB/s", string.Empty), (Measures.Speed(41_800_000), Measures.Speed(820_000), Measures.Speed(0)));
        Assert.Equal(
            ("about 2 min left", "about 35s left", "about 3 h 5 min left", "a few seconds left", string.Empty),
            (Measures.Left(102), Measures.Left(35), Measures.Left((3 * 3600) + 300), Measures.Left(2), Measures.Left(null)));
        Assert.Equal("262,144", Measures.Count(262_144));
    }

    [Fact]
    public void An_address_is_read_before_anything_is_sent_and_a_bad_one_is_said_plainly()
    {
        Assert.Equal(new Uri("http://192.168.1.20:8000/v1"), ProviderFacts.ReadAddress(" http://192.168.1.20:8000/v1 ").Address);
        Assert.StartsWith("Type the server's address", ProviderFacts.ReadAddress(string.Empty).Problem, StringComparison.Ordinal);
        Assert.StartsWith("That is not an address AG1 Sharp can reach.", ProviderFacts.ReadAddress("ftp://example.com").Problem, StringComparison.Ordinal);
        Assert.StartsWith("That is not an address AG1 Sharp can reach.", ProviderFacts.ReadAddress("my server").Problem, StringComparison.Ordinal);
        (Uri? address, string problem) = ProviderFacts.ReadAddress("https://user:private@models.example.com/v1");
        Assert.Null(address);
        Assert.Contains("Remove the username", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("private", problem, StringComparison.Ordinal);
        Assert.Equal("Leave out anything after a ? or a # in the address.", ProviderFacts.ReadAddress("https://llm.example.com/v1?key=1").Problem);
    }

    [Fact]
    public async Task The_main_providers_stand_on_their_own_and_the_others_sit_under_Another_provider_with_their_key_pages()
    {
        var providers = new ProvidersViewModel(new SampleProviderDirectory(), new InlineUi());
        await providers.LoadAsync(Ct);

        Assert.Equal(["anthropic"], providers.ConnectedRows.Select(static row => row.Id), StringComparer.Ordinal);
        Assert.Equal(["openai", "google", "xai", "deepseek"], providers.MainToAdd.Select(static row => row.Id), StringComparer.Ordinal);
        Assert.Equal(["mistral", "moonshot", "openrouter"], providers.OthersToAdd.Select(static row => row.Id), StringComparer.Ordinal);
        ProviderRow openai = providers.MainToAdd.First();
        Assert.Equal(("GPT and o-series models", "openai.png", new Uri("https://platform.openai.com/api-keys")), (openai.Description, openai.Mark, openai.KeyPage));
        Assert.Null(providers.OthersToAdd.Single(static row => string.Equals(row.Id, "moonshot", StringComparison.Ordinal)).Mark);
    }

    [Fact]
    public async Task A_key_is_trimmed_sent_once_and_a_refusal_keeps_the_field_open_with_the_providers_words()
    {
        var providers = new ProvidersViewModel(new SampleProviderDirectory(), new InlineUi());
        await providers.LoadAsync(Ct);
        ProviderRow openai = providers.MainToAdd.First();
        providers.Open(openai);

        Assert.False(await providers.SaveAsync(openai, "bad-key-0123456789abcdef", Ct));
        Assert.True(openai.IsOpen);
        Assert.Equal("Not saved: the provider said this key is not valid. Copy it again from its key page", openai.Note);

        Assert.True(await providers.SaveAsync(openai, "  sk-good-0123456789abcdef  ", Ct));
        Assert.Contains(providers.ConnectedRows, static row => string.Equals(row.Id, "openai", StringComparison.Ordinal));
        Assert.DoesNotContain("0123456789", openai.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_owners_own_server_is_read_then_checked_and_a_failure_is_said_plainly()
    {
        var providers = new ProvidersViewModel(new SampleProviderDirectory(), new InlineUi());

        Assert.False(await providers.SaveAddressAsync("not an address", string.Empty, Ct));
        Assert.StartsWith("That is not an address", providers.AddressNote, StringComparison.Ordinal);
        providers.AddressEdited(keyCleared: false);
        Assert.Empty(providers.AddressNote);
        providers.AddressEdited(keyCleared: true);
        providers.AddressEdited(keyCleared: false);
        Assert.Contains("Paste the API key again", providers.AddressNote, StringComparison.Ordinal);
        providers.ClearAddressNote();
        Assert.Empty(providers.AddressNote);
        Assert.False(await providers.SaveAddressAsync("http://192.168.1.20:8000/v1", string.Empty, Ct));
        Assert.Equal("Not added: nothing answered at http://192.168.1.20:8000. Check that the server runs and the address is right", providers.AddressNote);
    }

    [Fact]
    public void Another_view_opens_Settings_at_a_named_page_and_the_gallery_shows_only_when_asked()
    {
        Assert.Equal(("models.local", "access", "connections.github", "models"), (SettingsSection.Of("models.local")!.Page, SettingsSection.Of("access")!.Page, SettingsSection.Of("connections.github")!.Page, SettingsSection.Of("secrets")!.Page));
        Assert.Null(SettingsSection.Of("record"));
        Assert.DoesNotContain(SettingsSection.All, static area => string.Equals(area.Page, "gallery", StringComparison.Ordinal));
        Assert.Equal(
            ["General", "Appearance", "Models", "Local models", "Usage and cost", "Access", "Agents", "Memories", "Working memory", "Skills", "MCP servers", "GitHub", "Web search", "Folders and tools", "Keyboard", "About"],
            SettingsSection.Areas.Select(static area => area.Label),
            StringComparer.Ordinal);
    }

    [Fact]
    public void A_shipped_window_never_offers_or_opens_the_gallery()
    {
        // Only a debug build sets GalleryShown (App, under #if DEBUG, from AG1S_DESKTOP_SAMPLES=1); by default it is off.
        Assert.False(SettingsSection.GalleryShown);
        Assert.DoesNotContain(SettingsSection.All, static area => string.Equals(area.Page, SettingsSection.Gallery.Page, StringComparison.Ordinal));
        Assert.DoesNotContain(SettingsSection.Areas, static area => string.Equals(area.Page, SettingsSection.Gallery.Page, StringComparison.Ordinal));
        Assert.Null(SettingsSection.Of("gallery"));
        Assert.DoesNotContain(SettingsIndex.All, static entry => string.Equals(entry.Page, "gallery", StringComparison.Ordinal));
    }

    [Fact]
    public void Durations_read_as_a_person_says_them()
    {
        Assert.Equal(
            ("38s", "1s", "4 min", "2 min", "1 h 12 min", "3 h"),
            (Measures.Duration(TimeSpan.FromSeconds(38)), Measures.Duration(TimeSpan.FromMilliseconds(200)), Measures.Duration(TimeSpan.FromSeconds(245)), Measures.Duration(TimeSpan.FromSeconds(102)), Measures.Duration(TimeSpan.FromMinutes(72)), Measures.Duration(TimeSpan.FromHours(3))));
    }
}
