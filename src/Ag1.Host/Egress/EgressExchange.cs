namespace Ag1.Host.Egress;

/// <summary>What came back for one request: the status, the headers a tool is given, and the body as it is handed over.</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Headers">The response's headers without <c>Set-Cookie</c>, <c>Set-Cookie2</c> and the hop-by-hop ones.</param>
/// <param name="Body">The body as received, not decompressed, cut at the most the tool would take.</param>
/// <param name="Truncated">Whether the body was longer than that.</param>
internal sealed record EgressExchange(int Status, IReadOnlyList<KeyValuePair<string, string>> Headers, byte[] Body, bool Truncated);
