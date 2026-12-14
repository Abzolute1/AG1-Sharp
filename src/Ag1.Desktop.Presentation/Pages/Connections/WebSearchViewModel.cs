using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Connections → Web search (2026-12-03): the search the agent uses, the region of its results and where sites' icons come from, as
/// the Host holds them (<c>web.settings.get</c>), each saved at once (<c>web.settings.set</c>); and the Brave Search key, kept in the
/// vault (<c>secret.set</c> as <c>provider/brave-search</c>), never shown again; and the same for the Tavily key (<c>provider/tavily-search</c>,
/// 2026-12-13). Both keys may be kept at once: the search chosen decides which is used. Only the owner's window changes them.
/// </summary>
public sealed partial class WebSearchViewModel : SettingsPageModel
{
    /// <summary>The secret's kind and name of the Brave Search key.</summary>
    public const string KeyKind = "provider";

    /// <summary>The secret's name of the Brave Search key.</summary>
    public const string KeyName = "brave-search";

    /// <summary>The secret's name of the Tavily key.</summary>
    public const string TavilyKeyName = "tavily-search";

    public WebSearchViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>The searches, as value and name, in order.</summary>
    public static IReadOnlyList<(string Value, string Name)> Providers { get; } =
    [
        ("auto", "DuckDuckGo, then Bing when it cannot answer"),
        ("duckduckgo", "DuckDuckGo first"),
        ("bing", "Bing first"),
        ("brave", "Brave Search, with your key"),
        ("tavily", "Tavily, with your key"),
    ];

    /// <summary>Where icons come from, as value and name, in order.</summary>
    public static IReadOnlyList<(string Value, string Name)> IconSources { get; } =
    [
        (WebIconSources.Site, "From each site itself"),
        (WebIconSources.Service, "From DuckDuckGo's icon service"),
        (WebIconSources.None, "No icons, a letter for each site"),
    ];

    /// <summary>The search chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProviderLine))]
    public partial string Provider { get; private set; } = "auto";

    /// <summary>The region chosen; empty for any.</summary>
    [ObservableProperty]
    public partial string Region { get; private set; } = string.Empty;

    /// <summary>Where icons come from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconsLine))]
    public partial string Icons { get; private set; } = WebIconSources.Site;

    /// <summary>Whether a Brave Search key is kept.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProviderLine), nameof(KeyLine))]
    public partial bool HasKey { get; private set; }

    /// <summary>Whether a Tavily key is kept.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProviderLine), nameof(TavilyKeyLine))]
    public partial bool HasTavilyKey { get; private set; }

    /// <summary>The regions the Host offers, as value and name.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<(string Value, string Name)> Regions { get; private set; } = [(string.Empty, "Any region")];

    /// <summary>What the chosen search does, in one line.</summary>
    public string ProviderLine => Provider switch
    {
        "brave" when !HasKey => "Add your Brave Search key below. Until then the searches without a key answer.",
        "brave" => "Brave Search answers first, with your key; DuckDuckGo and Bing when it cannot.",
        "tavily" when !HasTavilyKey => "Add your Tavily key below. Until then the searches without a key answer.",
        "tavily" => "Searches go to Tavily first, with your key; DuckDuckGo and Bing when it cannot.",
        "bing" => "Bing's public results answer first; DuckDuckGo when Bing cannot. No account and no key.",
        "duckduckgo" => "DuckDuckGo answers first; Bing when DuckDuckGo cannot. No account and no key.",
        _ => "DuckDuckGo answers first, and Bing when DuckDuckGo cannot. Recent news comes with its dates. No account and no key.",
    };

    /// <summary>What the chosen icon source sees, in one line.</summary>
    public string IconsLine => Icons switch
    {
        WebIconSources.Service => "DuckDuckGo's icon service is told the name of each site this window shows, and nothing else.",
        WebIconSources.None => "No site is asked for an icon. Each site shows its first letter.",
        _ => "Each site is asked for its own icon, so no other service learns which sites you read.",
    };

    /// <summary>Whether a key is kept, in words.</summary>
    public string KeyLine => HasKey ? "A key is kept in Windows' credential store. It is sent to Brave Search alone." : "No key yet. Brave gives one with a free account at search.brave.com.";

    /// <summary>Whether a Tavily key is kept, in words.</summary>
    public string TavilyKeyLine => HasTavilyKey ? "A key is kept in Windows' credential store. It is sent to Tavily alone." : "No key yet. Tavily gives one with a free account at tavily.com.";

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        WebSettingsBody settings = await Calls.CallAsync<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        Ui.Post(() => Take(settings));
        return false;
    }

    /// <summary>Chooses the search.</summary>
    public Task<bool> SetProviderAsync(string provider, CancellationToken cancellationToken) =>
        string.Equals(provider, Provider, StringComparison.Ordinal) ? Task.FromResult(true) : SetAsync(new WebSettingsSetBody(Provider: provider), "Saved. Searches start with " + NameOf(Providers, provider) + ".", cancellationToken);

    /// <summary>Chooses the region of results.</summary>
    public Task<bool> SetRegionAsync(string region, CancellationToken cancellationToken) =>
        string.Equals(region, Region, StringComparison.Ordinal) ? Task.FromResult(true) : SetAsync(new WebSettingsSetBody(Region: region), "Saved. Results favour " + NameOf(Regions, region) + ".", cancellationToken);

    /// <summary>Chooses where icons come from.</summary>
    public Task<bool> SetIconsAsync(string icons, CancellationToken cancellationToken) =>
        string.Equals(icons, Icons, StringComparison.Ordinal) ? Task.FromResult(true) : SetAsync(new WebSettingsSetBody(Icons: icons), "Saved.", cancellationToken);

    /// <summary>Keeps the Brave Search key in the vault; the Host asks the owner to confirm. The key is never read back.</summary>
    public Task<bool> SetKeyAsync(string key, CancellationToken cancellationToken) =>
        KeepAsync(KeyName, key, kept => HasKey = kept, "Saved. Brave Search can answer now.", cancellationToken);

    /// <summary>Removes the Brave Search key from the vault.</summary>
    public Task<bool> RemoveKeyAsync(CancellationToken cancellationToken) =>
        !HasKey ? Task.FromResult(false) : ForgetAsync(KeyName, () => HasKey = false, Removed("brave"), cancellationToken);

    /// <summary>Keeps the Tavily key in the vault; the Host asks the owner to confirm. The key is never read back.</summary>
    public Task<bool> SetTavilyKeyAsync(string key, CancellationToken cancellationToken) =>
        KeepAsync(TavilyKeyName, key, kept => HasTavilyKey = kept, "Saved. Tavily can answer now.", cancellationToken);

    /// <summary>Removes the Tavily key from the vault.</summary>
    public Task<bool> RemoveTavilyKeyAsync(CancellationToken cancellationToken) =>
        !HasTavilyKey ? Task.FromResult(false) : ForgetAsync(TavilyKeyName, () => HasTavilyKey = false, Removed("tavily"), cancellationToken);

    /// <summary>Said once a key is removed: searches fall back to DuckDuckGo and Bing only when the removed key's search is the one chosen.</summary>
    private string Removed(string provider) =>
        string.Equals(Provider, provider, StringComparison.Ordinal) ? "Removed. Searches use DuckDuckGo and Bing." : "Removed.";

    private static string NameOf(IReadOnlyList<(string Value, string Name)> choices, string value) =>
        choices.FirstOrDefault(choice => string.Equals(choice.Value, value, StringComparison.Ordinal)).Name ?? value;

    private Task<bool> KeepAsync(string name, string key, Action<bool> kept, string done, CancellationToken cancellationToken)
    {
        string trimmed = (key ?? string.Empty).Trim();
        if (!CanChange || trimmed.Length == 0)
        {
            return Task.FromResult(false);
        }

        return SaveAsync(
            async () =>
            {
                SecretStatusBody status = await Calls.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody(KeyKind, name, Encoding.UTF8.GetBytes(trimmed)), cancellationToken).ConfigureAwait(false);
                Ui.Post(() => kept(status.Present));
            },
            done);
    }

    private Task<bool> ForgetAsync(string name, Action gone, string done, CancellationToken cancellationToken) =>
        !CanChange ? Task.FromResult(false) : SaveAsync(
            async () =>
            {
                _ = await Calls.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, new SecretRefBody(KeyKind, name), cancellationToken).ConfigureAwait(false);
                Ui.Post(gone);
            },
            done);

    private Task<bool> SetAsync(WebSettingsSetBody change, string done, CancellationToken cancellationToken) =>
        !CanChange ? Task.FromResult(false) : SaveAsync(
            async () =>
            {
                WebSettingsBody now = await Calls.CallAsync<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, change, cancellationToken).ConfigureAwait(false);
                Ui.Post(() => Take(now));
            },
            done);

    private void Take(WebSettingsBody settings)
    {
        Regions = [.. settings.Regions.Select(static region => (region.Value, region.Name))];
        (Provider, Region, Icons, HasKey, HasTavilyKey) = (settings.Provider, settings.Region, settings.Icons, settings.BraveKey, settings.TavilyKey);
    }
}
