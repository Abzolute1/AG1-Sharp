using System.Net;
using Ag1.Host.Egress;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Support;

/// <summary>
/// The connector seam of a remote profile's test (plan revision 68, design notes C6): every
/// request has passed the provider egress's checks of origin, address and key, and its connection is then led, plain,
/// to the loopback fixture server. It counts the connections and keeps each checked address.
/// </summary>
internal sealed class FixtureConnector(FixtureServer server) : IProviderConnector
{
    private readonly Lock _gate = new();
    private readonly List<IPAddress> _addresses = [];

    /// <summary>How many connections were asked for.</summary>
    public int Connections
    {
        get
        {
            lock (_gate)
            {
                return _addresses.Count;
            }
        }
    }

    /// <summary>The checked address of each connection, in order.</summary>
    public IReadOnlyList<IPAddress> Addresses
    {
        get
        {
            lock (_gate)
            {
                return [.. _addresses];
            }
        }
    }

    public Task<Stream> ConnectAsync(IPAddress address, int port, string host, bool secure, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _addresses.Add(address);
        }

        return new ProviderConnector().ConnectAsync(IPAddress.Loopback, server.Port, host, secure: false, cancellationToken);
    }
}
