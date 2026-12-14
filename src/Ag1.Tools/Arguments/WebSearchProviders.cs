namespace Ag1.Tools.Arguments;

/// <summary>
/// The searches <c>web_search</c> can use (2026-12-03), their order and the sites each reaches. With no key, DuckDuckGo first and
/// Bing's public feeds when DuckDuckGo refuses, fails or finds nothing; news, with dates, from Bing News when the question is about
/// something recent. Brave, when the user added its key in Settings (kept in the vault; the Host adds it to the request, the tool host
/// never sees it), first and the keyless ones after it. Tavily (2026-12-13), when the user added its key, the same way: first, its own
/// news topic for a question about something recent, and the keyless ones after it.
/// </summary>
public static class WebSearchProviders
{
    /// <summary>The keyless order: DuckDuckGo, then Bing's feeds.</summary>
    public const string Auto = "auto";

    /// <summary>DuckDuckGo first.</summary>
    public const string DuckDuckGo = "duckduckgo";

    /// <summary>Bing's public feeds first.</summary>
    public const string Bing = "bing";

    /// <summary>Brave Search with the user's key, then the keyless ones.</summary>
    public const string Brave = "brave";

    /// <summary>Tavily's search with the user's key, then the keyless ones.</summary>
    public const string Tavily = "tavily";

    /// <summary>DuckDuckGo's HTML results page.</summary>
    public const string DuckDuckGoHtml = "https://html.duckduckgo.com/html/";

    /// <summary>DuckDuckGo's lite results page.</summary>
    public const string DuckDuckGoLite = "https://lite.duckduckgo.com/lite/";

    /// <summary>Bing's web results as an RSS feed.</summary>
    public const string BingWeb = "https://www.bing.com/search";

    /// <summary>Bing's news results as an RSS feed, each with its date and publisher.</summary>
    public const string BingNews = "https://www.bing.com/news/search";

    /// <summary>Brave Search's web API.</summary>
    public const string BraveApi = "https://api.search.brave.com/res/v1/web/search";

    /// <summary>The origin of Brave's API, the only one the Host adds the user's Brave key to.</summary>
    public const string BraveOrigin = "https://api.search.brave.com";

    /// <summary>The vault's reference of the user's Brave key: secret kind <c>provider</c>, name <c>brave-search</c>.</summary>
    public const string BraveSecretRef = "brave-search";

    /// <summary>Tavily's search API, asked with a JSON POST.</summary>
    public const string TavilyApi = "https://api.tavily.com/search";

    /// <summary>The origin of Tavily's API, the only one the Host adds the user's Tavily key to.</summary>
    public const string TavilyOrigin = "https://api.tavily.com";

    /// <summary>The vault's reference of the user's Tavily key: secret kind <c>provider</c>, name <c>tavily-search</c>.</summary>
    public const string TavilySecretRef = "tavily-search";

    /// <summary>Every origin a search may reach, whatever the user chose: an approval shows them all.</summary>
    public static IReadOnlyList<string> Origins { get; } = ["https://html.duckduckgo.com", "https://lite.duckduckgo.com", "https://www.bing.com", BraveOrigin, TavilyOrigin];

    /// <summary>The choices, in the order Settings lists them.</summary>
    public static IReadOnlyList<string> All { get; } = [Auto, DuckDuckGo, Bing, Brave, Tavily];

    /// <summary>The recencies a search may ask for.</summary>
    public static IReadOnlyList<string> Recencies { get; } = ["day", "week", "month", "year"];
}
