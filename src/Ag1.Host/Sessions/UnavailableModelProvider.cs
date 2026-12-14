using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.Sessions;

/// <summary>
/// The model of a session that was given none: a request ends with a typed error that says how to choose one, instead of a
/// silent default (design spec §10.4 rule 2; plan revision 68, C1; audit 2026-12-02, P1). Choosing one takes effect at the
/// session's next turn, without a restart.
/// </summary>
internal sealed class UnavailableModelProvider : IModelProvider<ModelRequest, ModelEvent>
{
    public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken) =>
        throw new ProviderException(
            ErrorCodes.ProviderUnavailable,
            "No model is set up yet: add a provider's key under Settings, Providers (or run ag1s provider add), or pick a local model in the model menu, then send your message again.");
}
