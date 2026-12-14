using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Web search's answers for the scripted Host (a debug build's gallery, the UI rig): the choices as an owner who picked Brave Search and a
/// region would see them, without a key kept, so the page is pictured with its data rather than as an older Host's refusal. A change
/// is kept and answered back as the Host would.
/// </summary>
public static class WebSearchSamples
{
    private static readonly WebRegionBody[] Regions =
    [
        new(string.Empty, "Any region"),
        new("us-en", "United States (English)"),
        new("uk-en", "United Kingdom (English)"),
        new("de-de", "Germany (German)"),
        new("fr-fr", "France (French)"),
    ];

    /// <summary>Adds <c>web.settings.get</c> and <c>web.settings.set</c> to <paramref name="calls"/>.</summary>
    public static void Install(SampleSettingsCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        WebSettingsBody now = new("brave", "uk-en", WebIconSources.Site, BraveKey: false, ["auto", "duckduckgo", "bing", "brave", "tavily"], Regions);
        Lock gate = new();
        _ = calls.On<EmptyBody, WebSettingsBody>(WebMethods.SettingsGet, _ =>
        {
            lock (gate)
            {
                return now;
            }
        });
        _ = calls.On<WebSettingsSetBody, WebSettingsBody>(WebMethods.SettingsSet, change =>
        {
            lock (gate)
            {
                now = now with { Provider = change.Provider ?? now.Provider, Region = change.Region ?? now.Region, Icons = change.Icons ?? now.Icons };
                return now;
            }
        });
    }
}
