using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Connections → Web search bound to the Host (2026-12-03): the search, the region and the icon source read from
/// <c>web.settings.get</c> and each saved at once with <c>web.settings.set</c>; the Brave key and the Tavily key kept with
/// <c>secret.set</c> and never read back; a window that is not the owner's changes nothing. The Host is a scripted stand-in.
/// </summary>
public sealed class WebSearchPageTests
{
    private static readonly IReadOnlyList<WebRegionBody> Regions = [new(string.Empty, "Any region"), new("us-en", "United States (English)"), new("no-no", "Norway (Norwegian)")];

    [Fact]
    public async Task The_page_reads_the_choices_and_saves_each_at_once()
    {
        WebSettingsBody now = new("auto", string.Empty, WebIconSources.Site, false, ["auto", "duckduckgo", "bing", "brave"], Regions);
        var host = new SampleSettingsCalls()
            .On<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, _ => now)
            .On<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, change => now = now with { Provider = change.Provider ?? now.Provider, Region = change.Region ?? now.Region, Icons = change.Icons ?? now.Icons });
        var page = new WebSearchViewModel(host, new InlineUi());

        await page.LoadAsync(TestContext.Current.CancellationToken);
        bool region = await page.SetRegionAsync("no-no", TestContext.Current.CancellationToken);
        bool icons = await page.SetIconsAsync(WebIconSources.Service, TestContext.Current.CancellationToken);

        Assert.True(region && icons);
        Assert.Equal(("auto", "no-no", WebIconSources.Service), (page.Provider, page.Region, page.Icons));
        Assert.Equal(["Any region", "United States (English)", "Norway (Norwegian)"], page.Regions.Select(static choice => choice.Name), StringComparer.Ordinal);
        Assert.Equal("Saved.", page.Note);
        Assert.Contains("told the name of each site", page.IconsLine, StringComparison.Ordinal);
        Assert.Equal([WebMethods.SettingsGet, WebMethods.SettingsSet, WebMethods.SettingsSet], host.Sent.Select(static sent => sent.Method), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Brave_asks_for_a_key_until_one_is_kept_and_the_key_goes_to_the_vault_alone()
    {
        WebSettingsBody now = new("brave", "us-en", WebIconSources.Site, false, ["auto", "duckduckgo", "bing", "brave"], Regions);
        byte[]? kept = null;
        var host = new SampleSettingsCalls()
            .On<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, _ => now)
            .On<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, secret =>
            {
                kept = secret.ValueBase64.ToArray();
                return new SecretStatusBody(secret.Kind, secret.Name, true, "abcd1234");
            })
            .On<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, secret => new SecretStatusBody(secret.Kind, secret.Name, false));
        var page = new WebSearchViewModel(host, new InlineUi());

        await page.LoadAsync(TestContext.Current.CancellationToken);
        string before = page.ProviderLine;
        bool saved = await page.SetKeyAsync("  BSA-test-key-0123456789  ", TestContext.Current.CancellationToken);

        Assert.StartsWith("Add your Brave Search key", before, StringComparison.Ordinal);
        Assert.True(saved && page.HasKey);
        Assert.Equal("BSA-test-key-0123456789", Encoding.UTF8.GetString(kept!));
        SecretSetBody sent = (SecretSetBody)host.Sent.Single(static call => call.Method is UiMethods.SecretSet).Body;
        Assert.Equal(("provider", "brave-search"), (sent.Kind, sent.Name));
        Assert.StartsWith("Brave Search answers first", page.ProviderLine, StringComparison.Ordinal);
        Assert.DoesNotContain("BSA-test-key", page.KeyLine + page.Note, StringComparison.Ordinal);

        Assert.True(await page.RemoveKeyAsync(TestContext.Current.CancellationToken));
        Assert.False(page.HasKey);
    }

    [Fact]
    public async Task Tavily_is_offered_in_Brave_s_words_and_says_where_its_key_is_kept_and_where_it_is_sent()
    {
        WebSettingsBody now = new("auto", string.Empty, WebIconSources.Site, false, ["auto", "duckduckgo", "bing", "brave", "tavily"], Regions);
        var host = new SampleSettingsCalls()
            .On<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, _ => now)
            .On<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, change => now = now with { Provider = change.Provider ?? now.Provider })
            .On<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, secret => new SecretStatusBody(secret.Kind, secret.Name, true, "abcd1234"))
            .On<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, secret => new SecretStatusBody(secret.Kind, secret.Name, false));
        var page = new WebSearchViewModel(host, new InlineUi());

        await page.LoadAsync(TestContext.Current.CancellationToken);
        string noKey = page.TavilyKeyLine;
        Assert.True(await page.SetProviderAsync("tavily", TestContext.Current.CancellationToken));
        string chosenNoKey = page.ProviderLine;
        string? chosenNote = page.Note;
        Assert.True(await page.SetTavilyKeyAsync("  tvly-test-key-0123456789  ", TestContext.Current.CancellationToken));

        Assert.Contains(("tavily", "Tavily, with your key"), WebSearchViewModel.Providers);
        Assert.Equal("No key yet. Tavily gives one with a free account at tavily.com.", noKey);
        Assert.Equal("Saved. Searches start with Tavily, with your key.", chosenNote);
        Assert.Equal("Add your Tavily key below. Until then the searches without a key answer.", chosenNoKey);
        Assert.Equal("Searches go to Tavily first, with your key; DuckDuckGo and Bing when it cannot.", page.ProviderLine);
        Assert.Equal("A key is kept in Windows' credential store. It is sent to Tavily alone.", page.TavilyKeyLine);
        Assert.Equal((true, false), (page.HasTavilyKey, page.HasKey));
        Assert.StartsWith("No key yet. Brave", page.KeyLine, StringComparison.Ordinal);
        SecretSetBody sent = (SecretSetBody)host.Sent.Single(static call => call.Method is UiMethods.SecretSet).Body;
        Assert.Equal(("provider", "tavily-search", "tvly-test-key-0123456789"), (sent.Kind, sent.Name, Encoding.UTF8.GetString(sent.ValueBase64.ToArray())));
        Assert.DoesNotContain("tvly-test-key", page.TavilyKeyLine + page.ProviderLine + page.Note, StringComparison.Ordinal);

        Assert.True(await page.RemoveTavilyKeyAsync(TestContext.Current.CancellationToken));
        Assert.False(page.HasTavilyKey);
        SecretRefBody gone = (SecretRefBody)host.Sent.Single(static call => call.Method is UiMethods.SecretDelete).Body;
        Assert.Equal(("provider", "tavily-search"), (gone.Kind, gone.Name));
    }

    [Fact]
    public async Task Both_keys_may_be_kept_and_the_search_chosen_decides_which_line_shows()
    {
        WebSettingsBody now = new("brave", string.Empty, WebIconSources.Site, true, ["auto", "duckduckgo", "bing", "brave", "tavily"], Regions, TavilyKey: true);
        var host = new SampleSettingsCalls().On<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, _ => now);
        var page = new WebSearchViewModel(host, new InlineUi());

        await page.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal((true, true), (page.HasKey, page.HasTavilyKey));
        Assert.StartsWith("Brave Search answers first", page.ProviderLine, StringComparison.Ordinal);
        Assert.EndsWith("It is sent to Brave Search alone.", page.KeyLine, StringComparison.Ordinal);
        Assert.EndsWith("It is sent to Tavily alone.", page.TavilyKeyLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Removing_the_key_of_the_search_not_chosen_does_not_say_the_chosen_one_stopped()
    {
        WebSettingsBody now = new("tavily", string.Empty, WebIconSources.Site, true, ["auto", "duckduckgo", "bing", "brave", "tavily"], Regions, TavilyKey: true);
        var host = new SampleSettingsCalls()
            .On<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, _ => now)
            .On<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, secret => new SecretStatusBody(secret.Kind, secret.Name, false));
        var page = new WebSearchViewModel(host, new InlineUi());
        await page.LoadAsync(TestContext.Current.CancellationToken);

        Assert.True(await page.RemoveKeyAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Removed.", page.Note);
        Assert.Equal((false, true), (page.HasKey, page.HasTavilyKey));
        Assert.StartsWith("Searches go to Tavily first", page.ProviderLine, StringComparison.Ordinal);

        Assert.True(await page.RemoveTavilyKeyAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Removed. Searches use DuckDuckGo and Bing.", page.Note);
    }

    [Fact]
    public async Task A_window_that_is_not_the_owner_s_reads_the_choices_and_changes_nothing()
    {
        WebSettingsBody now = new("bing", string.Empty, WebIconSources.None, true, ["auto", "duckduckgo", "bing", "brave"], Regions);
        var host = new SampleSettingsCalls(owner: false).On<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, _ => now);
        var page = new WebSearchViewModel(host, new InlineUi());

        await page.LoadAsync(TestContext.Current.CancellationToken);

        Assert.False(await page.SetProviderAsync("auto", TestContext.Current.CancellationToken));
        Assert.False(await page.SetKeyAsync("key-0123456789", TestContext.Current.CancellationToken));
        Assert.False(await page.SetTavilyKeyAsync("key-0123456789", TestContext.Current.CancellationToken));
        Assert.Equal(("bing", WebIconSources.None, true), (page.Provider, page.Icons, page.HasKey));
        Assert.Single(host.Sent);
    }
}
