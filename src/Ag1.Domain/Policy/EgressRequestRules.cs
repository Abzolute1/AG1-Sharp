using Ag1.Domain.Errors;

namespace Ag1.Domain.Policy;

/// <summary>
/// What a well-formed egress request is, and its limits (design spec §7.5 and §7.6, "Host-mediated
/// egress"). A request that is not well-formed is refused with <see cref="ErrorCodes.EgressRequestInvalid"/>
/// before anything is recorded: nothing was asked of the network.
/// </summary>
public static class EgressRequestRules
{
    /// <summary>The largest request body.</summary>
    public const int MaxBodyBytes = 1024 * 1024;

    /// <summary>The largest response a request may ask for.</summary>
    public const int MaxResponseBytes = 16 * 1024 * 1024;

    /// <summary>How many requests one session may have under way at a time.</summary>
    public const int MaxConcurrentPerSession = 4;

    /// <summary>The most headers a request may carry.</summary>
    public const int MaxHeaders = 32;

    /// <summary>The longest header value.</summary>
    public const int MaxHeaderValueLength = 4_096;

    /// <summary>The method that may carry a body.</summary>
    public const string Post = "POST";

    private static readonly string[] Methods = ["GET", "HEAD", Post];

    private static readonly string[] SettableHeaders = ["Accept", "Accept-Language", "Content-Type", "If-None-Match", "If-Modified-Since", "Range"];

    /// <summary>Whether <paramref name="method"/> is one of the three a request may have.</summary>
    public static bool IsMethod(string? method) => Methods.Contains(method, StringComparer.Ordinal);

    /// <summary>The headers a tool may set, as the plan lists them.</summary>
    public static IReadOnlyList<string> AllowedHeaders => SettableHeaders;

    /// <summary>
    /// Checks the shape of a request and returns where it goes.
    /// </summary>
    /// <param name="method">The method; one of <c>GET</c>, <c>HEAD</c>, <c>POST</c>, in capitals.</param>
    /// <param name="target">The URL, as text the tool supplied.</param>
    /// <param name="headers">The headers the tool sets, as name and value.</param>
    /// <param name="hasBody">Whether the request carries a body.</param>
    /// <param name="maxResponseBytes">The most bytes of response the tool will take.</param>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.EgressRequestInvalid"/>: the request is malformed.</exception>
    public static EgressDestination Check(string? method, string? target, IReadOnlyList<KeyValuePair<string, string>>? headers, bool hasBody, int maxResponseBytes)
    {
        if (!IsMethod(method))
        {
            throw Invalid("The method is one of GET, HEAD and POST.");
        }

        if (hasBody && !string.Equals(method, Post, StringComparison.Ordinal))
        {
            throw Invalid("Only a POST carries a body.");
        }

        if (maxResponseBytes is < 1 or > MaxResponseBytes)
        {
            throw Invalid($"maxResponseBytes is 1 to {MaxResponseBytes}.");
        }

        if (headers is not null && (headers.Count > MaxHeaders || !headers.All(IsSettable)))
        {
            throw Invalid($"A request sets at most {MaxHeaders} headers, each one of {string.Join(", ", SettableHeaders)}, with a value of at most {MaxHeaderValueLength} printable ASCII characters.");
        }

        return EgressDestination.TryParse(target, out EgressDestination destination)
            ? destination
            : throw Invalid($"The URL is absolute, names a host, carries no user name or password and is at most {EgressDestination.MaxUrlBytes} bytes.");
    }

    private static bool IsSettable(KeyValuePair<string, string> header) =>
        SettableHeaders.Contains(header.Key, StringComparer.OrdinalIgnoreCase)
        && header.Value is { Length: <= MaxHeaderValueLength }
        && header.Value.All(static c => c is >= ' ' and <= '~');

    private static Ag1Exception Invalid(string what) => new(ErrorCodes.EgressRequestInvalid, "The egress request is malformed. " + what);
}
