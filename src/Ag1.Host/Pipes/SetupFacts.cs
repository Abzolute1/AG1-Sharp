using Ag1.Contracts.Ipc;
using Ag1.Domain.Ports;

namespace Ag1.Host.Pipes;

/// <summary>
/// The first-run facts of <c>host.status</c> with <c>setup: true</c> (first-run data of 2026-12-03), read from what <c>model.list</c>,
/// <c>provider.list</c> and <c>workspace.list</c> answer, so that a client chooses its first screen in one call. A Host composed
/// without providers has no model, key or server to name.
/// </summary>
internal static class SetupFacts
{
    public static async Task<HostSetupBody> ReadAsync(Providers.ModelMethods? models, Providers.ProviderMethods? providers, IWorkspaceGrantStore grants, CancellationToken cancellationToken)
    {
        bool granted = (await grants.ListAsync(cancellationToken).ConfigureAwait(false)).Count > 0;
        if (models is null || providers is null)
        {
            return new HostSetupBody(ModelReady: false, ModelsAvailable: 0, [], [], granted);
        }

        ModelListBody listed = await models.ListAsync(new ModelListRequestBody(), cancellationToken).ConfigureAwait(false);
        ProviderListBody found = await providers.ListAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ModelInfoBody> infos = listed.Models ?? [];
        bool ready = listed.Default is { } chosen && (listed.Models is null || infos.Any(info => string.Equals(info.Id, chosen, StringComparison.Ordinal) && info.Available));
        return new HostSetupBody(
            ready,
            infos.Count(static info => info.Available),
            [.. found.Providers.Where(static provider => provider.NeedsKey && provider.Fingerprint8 is not null).Select(static provider => provider.Id)],
            [.. found.Providers.Where(static provider => string.Equals(provider.Kind, ProviderWords.Local, StringComparison.Ordinal) && provider.Connected).Select(static provider => provider.Id)],
            granted,
            listed.Default);
    }
}
