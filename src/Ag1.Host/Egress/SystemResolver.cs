using System.Net;

namespace Ag1.Host.Egress;

/// <summary>
/// The system's resolver. It is asked only about a name the fixed rules have already let through, a fully
/// qualified public name (§7.6, destination rule 2), so that Windows never asks the local network on the Host's
/// behalf.
/// </summary>
internal sealed class SystemResolver : IEgressResolver
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
        await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
}
