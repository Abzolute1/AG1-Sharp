namespace Ag1.Domain.Providers;

/// <summary>
/// One request a provider sends (P5.4 contract 3; plan revision 61, C3). The headers that carry a key name it by reference
/// only: the egress reads it from the vault when it sends, so the provider never holds it.
/// </summary>
/// <param name="Method">The HTTP method.</param>
/// <param name="Uri">The absolute URI.</param>
/// <param name="Headers">The headers, none of them secret.</param>
/// <param name="SecretHeaders">The headers whose values come from the vault.</param>
/// <param name="Body">The body, if any.</param>
/// <param name="Scope">Where the request may go.</param>
public sealed record EgressRequest(
    string Method,
    Uri Uri,
    IReadOnlyList<KeyValuePair<string, string>> Headers,
    IReadOnlyList<SecretHeader> SecretHeaders,
    ReadOnlyMemory<byte>? Body,
    EgressScope Scope);
