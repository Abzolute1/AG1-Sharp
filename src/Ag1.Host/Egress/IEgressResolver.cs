using System.Net;

namespace Ag1.Host.Egress;

/// <summary>
/// The first seam of Host-mediated egress (design spec §7.6, "Test seam"): a name to its addresses. The Host
/// asks once per request and connects to an address of that one answer; it never asks again.
/// </summary>
internal interface IEgressResolver
{
    /// <summary>The addresses <paramref name="host"/> has; an empty list or an exception means it has none.</summary>
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);
}
