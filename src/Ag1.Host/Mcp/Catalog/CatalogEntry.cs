using System.Globalization;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// One server of the catalog, as read from the registry's <c>server.json</c> and its official metadata (the owner's request of
/// 2026-12-03), every text cleaned and bounded by <see cref="RegistryReader"/>.
/// </summary>
/// <param name="Id">Its registry name, such as <c>io.github.upstash/context7</c>.</param>
/// <param name="Title">The title its publisher gave it; null for none.</param>
/// <param name="Description">What it does, plain text.</param>
/// <param name="Version">Its version.</param>
/// <param name="Website">Its website, https; null for none.</param>
/// <param name="Repository">Its source repository, https; null for none.</param>
/// <param name="PublishedAt">When it was first published; null when not known.</param>
/// <param name="UpdatedAt">When the registry last changed it; null when not known.</param>
/// <param name="Deprecated">Whether its publisher marked it deprecated.</param>
/// <param name="StatusMessage">Why, in its publisher's words; null for none.</param>
/// <param name="Packages">Its packages to install and run on this PC.</param>
/// <param name="Remotes">Its addresses to reach it at.</param>
internal sealed record CatalogEntry(
    string Id,
    string? Title,
    string Description,
    string Version,
    string? Website,
    string? Repository,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? UpdatedAt,
    bool Deprecated,
    string? StatusMessage,
    IReadOnlyList<CatalogPackage> Packages,
    IReadOnlyList<CatalogRemote> Remotes)
{
    /// <summary>The icons its record names, at most eight, none fetched yet (D-P8-56).</summary>
    public IReadOnlyList<CatalogIcon> Icons { get; init; } = [];

    /// <summary>Its place on the curated list GitHub keeps, from 1; 0 when it is not on it.</summary>
    public int Rank { get; init; }

    /// <summary>How many people starred its repository, as GitHub's curated list said when this build's copy was made; 0 when not known.</summary>
    public int Stars { get; init; }

    /// <summary>
    /// Whether its publisher lists more than <see cref="CatalogCuration.BulkPublisher"/> servers in the registry: such publishers made most
    /// of the registry's tens of thousands of entries in late 2026, so their servers come after the others when nothing is searched.
    /// </summary>
    public bool Bulk { get; init; }

    /// <summary>Whether it is on the curated list.</summary>
    public bool Featured => Rank > 0;

    /// <summary>
    /// Whether its publisher's namespace is a domain the registry checked (<c>com.apify</c>), rather than a GitHub account or a name of its
    /// own: a sign that a company stands behind it.
    /// </summary>
    public bool DomainPublisher
    {
        get
        {
            string space = Id[..Id.IndexOf('/', StringComparison.Ordinal)];
            return space.Contains('.', StringComparison.Ordinal) && !space.StartsWith("io.github.", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// The GitHub account behind it: the owner of its repository on github.com, else the account of an <c>io.github.</c> name; null for
    /// neither. Checked against GitHub's own rule for account names.
    /// </summary>
    public string? GitHubOwner
    {
        get
        {
            string? owner = Repository is { } repository && Uri.TryCreate(repository, UriKind.Absolute, out Uri? address)
                && string.Equals(address.Host, "github.com", StringComparison.OrdinalIgnoreCase)
                ? address.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
                : Id.StartsWith("io.github.", StringComparison.OrdinalIgnoreCase) ? Id["io.github.".Length..Id.IndexOf('/', StringComparison.Ordinal)] : null;
            return owner is { Length: >= 1 and <= 39 } && owner.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-') && owner[0] != '-' ? owner : null;
        }
    }

    /// <summary>
    /// How much a person can learn about it before adding it: 2 for a publisher with a checked domain and a website or repository, 1 for a
    /// website or repository alone, 0 for neither, -1 for a server of a bulk publisher. Orders the servers after the curated list.
    /// </summary>
    public int Standing => Bulk ? -1 : (Website ?? Repository) is null ? 0 : DomainPublisher ? 2 : 1;

    /// <summary>
    /// Who publishes it, from the namespace of its name, which the registry checked: a GitHub account (<c>io.github.octo</c> is
    /// <c>octo</c>), a domain written backwards (<c>com.apify</c> is <c>apify.com</c>), or a name of its own.
    /// </summary>
    public string Publisher
    {
        get
        {
            string space = Id[..Id.IndexOf('/', StringComparison.Ordinal)];
            if (space.StartsWith("io.github.", StringComparison.OrdinalIgnoreCase))
            {
                return space["io.github.".Length..];
            }

            string[] labels = space.Split('.');
            return labels.Length > 1 ? string.Join('.', labels.Reverse()) : space;
        }
    }

    /// <summary>The name a person reads: its title, or the last part of its registry name in words.</summary>
    public string Name => Title ?? Words(Id[(Id.IndexOf('/', StringComparison.Ordinal) + 1)..]);

    /// <summary>Two letters to show for it when there is no logo.</summary>
    public string Initials
    {
        get
        {
            string[] words = Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(static word => char.IsLetterOrDigit(word[0])).ToArray();
            string letters = words.Length switch
            {
                0 => "?",
                1 => words[0].Length > 1 ? words[0][..2] : words[0],
                _ => string.Concat(words[0][..1], words[1][..1]),
            };
            return letters.ToUpperInvariant();
        }
    }

    /// <summary>Whether it can be installed and run on this PC.</summary>
    public bool Local => Packages.Count > 0;

    /// <summary>Whether it can be reached at an address.</summary>
    public bool Remote => Remotes.Count > 0;

    /// <summary>
    /// Whether every way to connect needs a key or token: a secret its publisher marked required, or a secret header of an address,
    /// which a server reached over the internet needs in practice whether marked or not.
    /// </summary>
    public bool CredentialsRequired =>
        Remotes.All(static remote => remote.Inputs.Any(static input => input.Secret)) && Packages.All(static package => package.Inputs.Any(static input => input.Secret && input.Required));

    /// <summary>A registry name in words: <c>github-mcp-server</c> is "Github mcp server".</summary>
    private static string Words(string name)
    {
        string spaced = name.Replace('-', ' ').Replace('_', ' ').Replace('.', ' ').Trim();
        return spaced.Length == 0 ? name : string.Concat(char.ToUpper(spaced[0], CultureInfo.InvariantCulture).ToString(), spaced[1..]);
    }
}
