using Ag1.Domain.Ids;
using Ag1.Kernel;

namespace Ag1.Host.Sessions;

/// <summary>
/// The options of a session's next turn with its working memory (context pass 2B): those its model gives, with the owner's setting for the
/// session or its model in place.
/// </summary>
internal sealed class WorkingConfiguration(ISessionConfiguration inner, WorkingSettings settings) : ISessionConfiguration
{
    /// <inheritdoc />
    public async ValueTask<KernelOptions> OptionsAsync(SessionId session, CancellationToken cancellationToken) =>
        settings.Apply(await inner.OptionsAsync(session, cancellationToken).ConfigureAwait(false), session);
}
