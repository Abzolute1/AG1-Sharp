using Ag1.Domain.Errors;

namespace Ag1.Domain.Policy;

/// <summary>
/// One entry of a policy's <c>egress</c> list (design spec §7.6, destination rule 4): a public name, or
/// <c>*.</c> and a public name, which stands for every name under it and never for the name itself. The scheme
/// is always <c>https</c> and the port always 443, because nothing else passes rule 1.
/// </summary>
public sealed record EgressAllowEntry
{
    /// <summary>The only scheme an entry has.</summary>
    public const string Scheme = "https";

    /// <summary>The only port an entry has.</summary>
    public const int Port = 443;

    private const string Wildcard = "*.";

    private EgressAllowEntry(string host) => Host = host;

    /// <summary>The name in lower case, or <c>*.</c> and the name.</summary>
    public string Host { get; }

    /// <summary>The entry as an origin: <c>https://example.com</c> or <c>https://*.example.com</c>.</summary>
    public string Origin => $"{Scheme}://{Host}";

    /// <summary>Creates an entry for a name or a wildcard.</summary>
    /// <exception cref="MalformedValueException">The host is neither a public name nor <c>*.</c> and one.</exception>
    public static EgressAllowEntry Create(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        string normal = host.ToLowerInvariant();
        string name = normal.StartsWith(Wildcard, StringComparison.Ordinal) ? normal[Wildcard.Length..] : normal;
        return EgressNames.IsPublic(name)
            ? new EgressAllowEntry(normal)
            : throw new MalformedValueException(ErrorCodes.TextMalformed, "An egress entry names a public host, or *. and a public host.");
    }

    /// <summary>Creates an entry from an origin as the client writes it: <c>https://host</c> or <c>https://*.host</c>.</summary>
    /// <exception cref="MalformedValueException">The text is not such an origin.</exception>
    public static EgressAllowEntry FromOrigin(string origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        const string Prefix = Scheme + "://";
        return origin.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            ? Create(origin[Prefix.Length..])
            : throw new MalformedValueException(ErrorCodes.TextMalformed, "An egress entry is written https://host or https://*.host.");
    }

    /// <summary>Whether a request to <paramref name="host"/> on <c>https</c> and port 443 matches this entry.</summary>
    public bool Matches(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return Host.StartsWith(Wildcard, StringComparison.Ordinal)
            ? host.Length > Host.Length - 1 && host.EndsWith(Host[1..], StringComparison.OrdinalIgnoreCase)
            : string.Equals(host, Host, StringComparison.OrdinalIgnoreCase);
    }
}
