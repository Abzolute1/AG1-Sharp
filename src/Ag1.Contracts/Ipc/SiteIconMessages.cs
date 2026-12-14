namespace Ag1.Contracts.Ipc;

/// <summary>
/// A site's icon for a client to show beside a web source (audit of 2026-12-03). The web tools fetch no icon: a client that shows a
/// source asks for its site's icon here, and the Host fetches it from DuckDuckGo's icon service once and keeps it on disk.
/// </summary>
public static class SiteIconMethods
{
    /// <summary>Owner only: the icon of one site, from the Host's cache or, when it has none, fetched once now.</summary>
    public const string Read = "site.icon";
}

/// <summary><c>site.icon</c>'s request.</summary>
/// <param name="Host">The site's host name, such as <c>docs.example.org</c>: a public name, without scheme, port or path.</param>
public sealed record SiteIconBody(string Host);

/// <summary>The answer to <c>site.icon</c>.</summary>
/// <param name="Host">The host asked about, in lower case.</param>
/// <param name="Icon">
/// The icon as 32 by 32 pixels of premultiplied BGRA, in base64, as a web source's icon was; absent when the site has none that could
/// be read, the Host is offline, or the icon service could not be reached (a client shows the site's first letter instead).
/// </param>
public sealed record SiteIconResultBody(string Host, string? Icon = null);
