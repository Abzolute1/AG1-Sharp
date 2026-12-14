using System.Net;
using System.Net.Sockets;

namespace Ag1.Host.Egress;

/// <summary>
/// The real last hop of a provider's request (plan revision 61, C3): a socket to the checked address and port, and, for an
/// <c>https</c> origin, TLS by <see cref="TlsConnector.SecureAsync"/> (TLS 1.2 or later, the system's trust store, no
/// validation callback). Nothing else is connected to.
/// </summary>
internal sealed class ProviderConnector : IProviderConnector
{
    /// <inheritdoc />
    public async Task<Stream> ConnectAsync(IPAddress address, int port, string host, bool secure, CancellationToken cancellationToken)
    {
        Socket? socket = new(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        NetworkStream network;
        try
        {
            socket.NoDelay = true;
            await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken).ConfigureAwait(false);
            network = new NetworkStream(socket, ownsSocket: true);
            socket = null;
        }
        finally
        {
            // Owned by the stream once it exists.
            socket?.Dispose();
        }

        return secure ? await TlsConnector.SecureAsync(network, host, cancellationToken).ConfigureAwait(false) : network;
    }
}
