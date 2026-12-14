using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.LiveSmoke;

/// <summary>The model egress of the key check: it sends nothing, ever.</summary>
internal sealed class NoModel : IEgressClient
{
    public Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken) =>
        throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "The live smoke gate's key check sends no model request.");
}
