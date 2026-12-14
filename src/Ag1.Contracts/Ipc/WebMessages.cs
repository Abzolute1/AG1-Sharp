using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>The web methods and event (2026-12-03): the user's web search choices, and each site a web tool contacts, live.</summary>
public static class WebMethods
{
    /// <summary>The user's web search choices: <see cref="WebSettingsBody"/>. Any role may read them.</summary>
    public const string SettingsGet = "web.settings.get";

    /// <summary>Changes the choices (<see cref="WebSettingsSetBody"/>; what is null stays); the owner's only. Answers the new choices.</summary>
    public const string SettingsSet = "web.settings.set";

    /// <summary>
    /// The event of a site a web tool contacts, as it is contacted and as the contact ends (<see cref="WebSiteBody"/>). Not durable:
    /// a client that missed it has the call's sources once the call is done.
    /// </summary>
    public const string Site = "web.site";
}

/// <summary>The states of <see cref="WebSiteBody.State"/>.</summary>
public static class WebSiteStates
{
    /// <summary>A search service is being asked.</summary>
    public const string Searching = "searching";

    /// <summary>A page of the site is being read.</summary>
    public const string Reading = "reading";

    /// <summary>The site answered.</summary>
    public const string Read = "read";

    /// <summary>The site could not be reached, or the request was refused or stopped.</summary>
    public const string Failed = "failed";
}

/// <summary>The search choices: where icons of sites come from.</summary>
public static class WebIconSources
{
    /// <summary>From each site itself (its favicon), through the Host's egress. The default.</summary>
    public const string Site = "site";

    /// <summary>From DuckDuckGo's icon service, which is told the site's name.</summary>
    public const string Service = "service";

    /// <summary>No icons: a letter mark for each site.</summary>
    public const string None = "none";
}

/// <summary>The event <c>web.site</c>: one site a web tool of a session contacts, and how far that contact is.</summary>
/// <param name="SessionId">The session whose call it is.</param>
/// <param name="OperationId">The call's operation.</param>
/// <param name="Host">The site's host name, such as <c>docs.example.org</c>.</param>
/// <param name="State">One of <see cref="WebSiteStates"/>.</param>
public sealed record WebSiteBody(SessionId SessionId, OperationId OperationId, string Host, string State);

/// <summary>The user's web search choices, and what can be chosen.</summary>
/// <param name="Provider">The search: <c>auto</c>, <c>duckduckgo</c>, <c>bing</c>, <c>brave</c> or <c>tavily</c>.</param>
/// <param name="Region">The region and language of results, such as <c>us-en</c>; empty for none.</param>
/// <param name="Icons">Where sites' icons come from: one of <see cref="WebIconSources"/>.</param>
/// <param name="BraveKey">Whether a Brave Search key is kept in the vault (secret kind <c>provider</c>, name <c>brave-search</c>).</param>
/// <param name="Providers">The searches that can be chosen, in order.</param>
/// <param name="Regions">The regions that can be chosen, as value and name, in order.</param>
/// <param name="TavilyKey">Whether a Tavily key is kept in the vault (secret kind <c>provider</c>, name <c>tavily-search</c>); false from an older Host.</param>
public sealed record WebSettingsBody(string Provider, string Region, string Icons, bool BraveKey, IReadOnlyList<string> Providers, IReadOnlyList<WebRegionBody> Regions, bool TavilyKey = false);

/// <summary>A region a search can be asked for.</summary>
/// <param name="Value">Its value, such as <c>us-en</c>; empty for none.</param>
/// <param name="Name">Its name for a person, such as <c>United States (English)</c>.</param>
public sealed record WebRegionBody(string Value, string Name);

/// <summary><c>web.settings.set</c>'s request; a member that is null stays as it is.</summary>
public sealed record WebSettingsSetBody(string? Provider = null, string? Region = null, string? Icons = null);
