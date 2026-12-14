namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Connections → Web search: what the agent's web search, its page reading and the site icons use, in plain words, above the choices
/// the Host offers (<see cref="WebSearchViewModel"/>).
/// </summary>
public static class WebSearchFacts
{
    /// <summary>The page's lead.</summary>
    public static string Lead => "The agent can search the web and read pages when a task needs it. Nothing needs setting up: it works without an account or a key.";

    /// <summary>What each part uses, as key and value rows.</summary>
    public static IReadOnlyList<(string Key, string Value)> Uses { get; } =
    [
        ("Searches with", "DuckDuckGo, and Bing's public results when DuckDuckGo cannot answer, through AG1 Sharp's own connection. Recent news comes with its dates. No account, no key, and nothing to pay."),
        ("Reads pages", "Only the address a search found or the agent was given: the page's main text with its headings, tables and code, or a PDF's text."),
        ("Site icons", "Asked of each site itself when this window shows a page the agent used, unless you choose otherwise below. Kept on this PC for 30 days."),
    ];

    /// <summary>How the agent goes online, in plain words.</summary>
    public static string Asking => "The agent's own commands never reach the internet. AG1 Sharp fetches each search and page on its behalf.";
}
