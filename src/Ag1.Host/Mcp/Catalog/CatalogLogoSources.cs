namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Where <see cref="CatalogIcons"/> may look for a server's logo (D-P8-56): which of its record's icons, in what order, and which website
/// stands for it. A record's icon is fetched only from a host the server answers for, as the registry's schema asks of clients; a code
/// host's or a package registry's website stands for no server.
/// </summary>
internal static class CatalogLogoSources
{
    /// <summary>Hosts whose icon is a code host's or a package registry's, not the server's: never asked for a website icon.</summary>
    private static readonly string[] Borrowed = ["github.com", "gitlab.com", "bitbucket.org", "npmjs.com", "pypi.org", "hub.docker.com", "docker.com", "nuget.org", "crates.io"];

    /// <summary>
    /// The order a record's icons are tried in: the theme asked first, then either, then the other; a declared side of
    /// <paramref name="side"/> or more first, smallest first, then undeclared, then smaller; decodable and trusted ones only; at most two.
    /// </summary>
    public static IReadOnlyList<CatalogIcon> Candidates(CatalogEntry entry, string theme, int side) => [.. entry.Icons
        .Where(icon => icon.Decodable && Trusted(entry, icon.Source))
        .OrderBy(icon => string.Equals(icon.Theme, theme, StringComparison.Ordinal) ? 0 : icon.Theme is null ? 1 : 2)
        .ThenBy(icon => icon.Side >= side ? icon.Side : icon.Side == 0 ? 4096 : 8192 - icon.Side)
        .Take(2)];

    /// <summary>The host whose website icon stands for <paramref name="entry"/>: its website's, else its first remote's when that is its publisher's own domain.</summary>
    public static string? SiteOf(CatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string? website = HostOf(entry.Website);
        if (website is not null && !Borrowed.Any(borrowed => Within(website, borrowed)))
        {
            return website;
        }

        string publisher = entry.Publisher.ToLowerInvariant();
        return entry.DomainPublisher ? entry.Remotes.Select(static remote => HostOf(remote.Url)).FirstOrDefault(host => host is not null && Within(host, publisher)) : null;
    }

    /// <summary>
    /// Whether a record's icon is on a host the server answers for, as the schema asks clients to check: its publisher's checked domain,
    /// its website's or a remote's domain, or GitHub's hosts of files and avatars. An icon anywhere else is not fetched.
    /// </summary>
    public static bool Trusted(CatalogEntry entry, Uri icon)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(icon);
        string host = icon.IdnHost.ToLowerInvariant();
        if (host is "raw.githubusercontent.com" or "avatars.githubusercontent.com" or "user-images.githubusercontent.com")
        {
            return true;
        }

        IEnumerable<string?> own = [entry.DomainPublisher ? entry.Publisher.ToLowerInvariant() : null, Domain(HostOf(entry.Website)), .. entry.Remotes.Select(static remote => Domain(HostOf(remote.Url)))];
        return own.Any(domain => domain is not null && !Borrowed.Contains(domain, StringComparer.Ordinal) && Within(host, domain));
    }

    private static string? HostOf(string? address) =>
        address is not null && Uri.TryCreate(address, UriKind.Absolute, out Uri? url) && url.HostNameType == UriHostNameType.Dns ? url.IdnHost.ToLowerInvariant() : null;

    /// <summary>A host's own domain, roughly: its last two labels, or three under a country's second level such as <c>co.uk</c>.</summary>
    private static string? Domain(string? host)
    {
        if (host is null)
        {
            return null;
        }

        string[] labels = host.Split('.');
        int keep = labels.Length >= 3 && labels[^1].Length == 2 && labels[^2].Length <= 3 ? 3 : 2;
        return labels.Length <= keep ? host : string.Join('.', labels[^keep..]);
    }

    private static bool Within(string host, string domain) =>
        string.Equals(host, domain, StringComparison.Ordinal) || host.EndsWith("." + domain, StringComparison.Ordinal);
}
