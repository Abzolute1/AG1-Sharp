using System.Globalization;
using System.Text;
using Ag1.Domain.Errors;

namespace Ag1.Domain.Policy;

/// <summary>
/// Where one egress request goes, taken from its URL (design spec §7.6, "Host-mediated egress"). It is what
/// the fixed destination rules 1 and 2 judge, before anything is resolved: the scheme, the port and the form
/// of the host.
/// </summary>
public sealed record EgressDestination
{
    /// <summary>The longest URL, in UTF-8 bytes.</summary>
    public const int MaxUrlBytes = 8_192;

    private const string Https = "https";
    private const int HttpsPort = 443;

    private EgressDestination(string origin, string scheme, string host, int port, bool hostIsLiteral, string pathAndQuery)
    {
        Origin = origin;
        Scheme = scheme;
        Host = host;
        Port = port;
        HostIsLiteral = hostIsLiteral;
        PathAndQuery = pathAndQuery;
    }

    /// <summary>
    /// The origin: the scheme, the host in lower case and the port, the port left out when it is the scheme's
    /// default, for example <c>https://example.com</c>.
    /// </summary>
    public string Origin { get; }

    /// <summary>The scheme, in lower case.</summary>
    public string Scheme { get; }

    /// <summary>The host as the URL names it, in lower case; an IPv6 literal in its brackets.</summary>
    public string Host { get; }

    /// <summary>The port; -1 when the URL names none and the scheme has no default.</summary>
    public int Port { get; }

    /// <summary>Whether the host is an IP address written out, in any of the forms a URL allows.</summary>
    public bool HostIsLiteral { get; }

    /// <summary>The path and the query, as they are sent. A fragment is not part of a request.</summary>
    public string PathAndQuery { get; }

    /// <summary>
    /// Reads a URL from text a tool supplied, which is not trusted to be one. False when it is not an absolute
    /// URL with a host, is longer than <see cref="MaxUrlBytes"/>, or carries a user name or a password.
    /// </summary>
    /// <param name="text">The text to read.</param>
    /// <param name="destination">Where the URL goes, when it is one.</param>
    public static bool TryParse(string? text, out EgressDestination destination)
    {
        destination = null!;
        if (string.IsNullOrEmpty(text)
            || Encoding.UTF8.GetByteCount(text) > MaxUrlBytes
            || text.Any(char.IsControl)
            || !Uri.TryCreate(text, UriKind.Absolute, out Uri? uri)
            || uri.Host.Length == 0
            || uri.UserInfo.Length > 0)
        {
            return false;
        }

        string scheme = uri.Scheme.ToLowerInvariant();
        string host = uri.Host.ToLowerInvariant();
        bool literal = uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6;
        string port = uri.IsDefaultPort || uri.Port < 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $":{uri.Port}");
        destination = new EgressDestination($"{scheme}://{host}{port}", scheme, host, uri.Port, literal, uri.PathAndQuery);
        return true;
    }

    /// <summary>
    /// The origin of the URL that <paramref name="text"/> is, or null when it is none. For the origins a catalog
    /// derives from a call's arguments.
    /// </summary>
    public static string? OriginOf(string? text) => TryParse(text, out EgressDestination destination) ? destination.Origin : null;

    /// <summary>
    /// What the fixed rules 1 and 2 hold against this destination, in their order: anything but <c>https</c> on
    /// port 443 (<see cref="ErrorCodes.EgressSchemeDenied"/>), an IP literal
    /// (<see cref="ErrorCodes.EgressAddressLiteral"/>), a host that is not a public name
    /// (<see cref="ErrorCodes.EgressNameNotPublic"/>). Null when both rules are met.
    /// </summary>
    public ErrorCode? Refusal()
    {
        if (!string.Equals(Scheme, Https, StringComparison.Ordinal) || Port != HttpsPort)
        {
            return ErrorCodes.EgressSchemeDenied;
        }

        if (HostIsLiteral)
        {
            return ErrorCodes.EgressAddressLiteral;
        }

        return EgressNames.IsPublic(Host) ? null : ErrorCodes.EgressNameNotPublic;
    }
}
