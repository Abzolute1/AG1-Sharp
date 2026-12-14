using Ag1.Domain.Providers;

namespace Ag1.Domain.Ports;

/// <summary>
/// The one way a provider reaches the network (design spec §5.4, P5.4 contract 3; plan revision 61,
/// design notes C3). The adapter checks the offline guard, the origin and every address the
/// name resolves to before it opens anything, reads the secret headers from the vault itself, follows no redirect,
/// and redacts every message it raises.
/// </summary>
public interface IEgressClient
{
    /// <summary>Sends <paramref name="request"/> and returns the response as it arrives; the caller disposes it.</summary>
    /// <exception cref="Errors.Ag1Exception">A refusal or a failure, with one of the codes <c>AG1-PRV-008</c> and <c>-011</c> to <c>-015</c>.</exception>
    Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken);
}
