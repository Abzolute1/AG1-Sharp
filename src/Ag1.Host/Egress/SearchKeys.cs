using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Tools.Arguments;

namespace Ag1.Host.Egress;

/// <summary>
/// The user's search keys on a tool host's request (Brave 2026-12-03, Tavily 2026-12-13): added by the Host when the request goes to
/// that search's API, read from the vault at the send, for that one origin alone: Brave's in <c>X-Subscription-Token</c>, Tavily's as
/// <c>Authorization: Bearer</c>. A tool host cannot set either header itself, never sees a key, and the journal records no header.
/// Without a key nothing is added, and the search refuses the request, which the search takes as it being unavailable.
/// </summary>
internal static class SearchKeys
{
    /// <summary>The header Brave's key goes in.</summary>
    public const string Header = "X-Subscription-Token";

    /// <summary>The header Tavily's key goes in, after <see cref="TavilyPrefix"/>.</summary>
    public const string TavilyHeader = "Authorization";

    /// <summary>What comes before Tavily's key in its header.</summary>
    public const string TavilyPrefix = "Bearer ";

    /// <summary>The headers to send: <paramref name="headers"/>, and the key when <paramref name="origin"/> is Brave's or Tavily's API's and one is kept.</summary>
    public static async Task<KeyValuePair<string, string>[]> WithKeyAsync(ISecretVault? vault, string origin, KeyValuePair<string, string>[] headers, CancellationToken cancellationToken)
    {
        (string Ref, string Header, string Prefix)? keyed = origin switch
        {
            WebSearchProviders.BraveOrigin => (WebSearchProviders.BraveSecretRef, Header, string.Empty),
            WebSearchProviders.TavilyOrigin => (WebSearchProviders.TavilySecretRef, TavilyHeader, TavilyPrefix),
            _ => null,
        };
        if (vault is null || keyed is not { } key)
        {
            return headers;
        }

        using SecretValue? secret = await vault.TryGetAsync(key.Ref, cancellationToken).ConfigureAwait(false);
        return secret is null ? headers : [.. headers, new KeyValuePair<string, string>(key.Header, key.Prefix + secret.Use(static span => new string(span)))];
    }
}
