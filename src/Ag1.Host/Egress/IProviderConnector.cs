using System.Net;

namespace Ag1.Host.Egress;

/// <summary>
/// The last hop of a provider's request (design spec P5.4 contract 3; plan revision 61, C3): a checked address and port to
/// a stream, secured with TLS when the origin is <c>https</c>. Nothing above it resolves or connects; tests put a
/// connector to a loopback fixture in its place.
/// </summary>
internal interface IProviderConnector
{
    /// <summary>Connects to <paramref name="address"/> on <paramref name="port"/> for <paramref name="host"/>.</summary>
    /// <exception cref="Exception">Any failure to connect or to secure the connection.</exception>
    Task<Stream> ConnectAsync(IPAddress address, int port, string host, bool secure, CancellationToken cancellationToken);
}
