using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel;

namespace Ag1.Host.Sessions;

/// <summary>
/// Where a session's project instructions come from (2026-12-10): its workspace's file, read again before each of its turns, and only while
/// the folder is granted and the owner has not turned them off. Loading them does not mark the session as having read outside content:
/// the file is the owner's, in a folder the owner granted, and its framing tells the model it cannot widen what the harness allows.
/// </summary>
/// <param name="reader">The journal, which names a session's workspace.</param>
/// <param name="grants">The workspace grants.</param>
/// <param name="on">Whether the owner lets sessions load them; on unless turned off.</param>
internal sealed class ProjectInstructionsSource(IJournalReader reader, IWorkspaceGrantStore grants, Func<bool> on)
{
    /// <summary>What <paramref name="session"/>'s folder holds now; null when nothing is loaded for it.</summary>
    public async Task<InstructionsRead?> ReadAsync(SessionId session, CancellationToken cancellationToken) =>
        on() && await SessionCatalogs.GrantOfAsync(reader, grants, session, cancellationToken).ConfigureAwait(false) is { } grant ? ProjectInstructionsFile.Read(grant) : null;

    /// <summary>What the folder of <paramref name="grant"/> holds now; null when nothing is loaded for it.</summary>
    public InstructionsRead? Read(WorkspaceGrant grant) => on() ? ProjectInstructionsFile.Read(grant) : null;

    /// <summary><paramref name="options"/> with the instructions <paramref name="session"/>'s next turn is sent with.</summary>
    public async Task<KernelOptions> ApplyAsync(SessionId session, KernelOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.WithInstructions((await ReadAsync(session, cancellationToken).ConfigureAwait(false))?.Found);
    }
}
