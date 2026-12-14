using Ag1.Domain.Ids;
using Ag1.Kernel;

namespace Ag1.Host.Sessions;

/// <summary>
/// The options of a session's next turn with its project instructions as its folder holds them now (2026-12-10): asked before each turn, so
/// a change of the file takes effect at the next turn and never in the middle of one.
/// </summary>
/// <param name="inner">The options before the instructions.</param>
/// <param name="source">Where the instructions come from.</param>
internal sealed class InstructionsConfiguration(ISessionConfiguration inner, ProjectInstructionsSource source) : ISessionConfiguration
{
    /// <inheritdoc />
    public async ValueTask<KernelOptions> OptionsAsync(SessionId session, CancellationToken cancellationToken) =>
        await source.ApplyAsync(session, await inner.OptionsAsync(session, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
}
