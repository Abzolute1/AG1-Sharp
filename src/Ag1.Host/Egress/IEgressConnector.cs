using System.Net;

namespace Ag1.Host.Egress;

/// <summary>
/// The second seam of Host-mediated egress (design spec §7.6, "Test seam", revision 8): an address the Host
/// has checked, and the name the request is for, to a stream that is already secured. The connector alone
/// decides where the bytes go; nothing above it resolves or connects.
/// </summary>
internal interface IEgressConnector
{
    /// <summary>Connects to <paramref name="address"/> for <paramref name="host"/> and returns the secured stream.</summary>
    /// <exception cref="Exception">Any failure to connect or to secure the connection.</exception>
    Task<Stream> ConnectAsync(IPAddress address, string host, CancellationToken cancellationToken);
}
