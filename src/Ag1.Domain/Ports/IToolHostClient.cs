using Ag1.Domain.Ids;
using Ag1.Domain.Tools;

namespace Ag1.Domain.Ports;

/// <summary>
/// The way to the tool hosts of a session: one per tier, started on demand (design spec §7.5). The operation
/// executor is its only caller, and it calls <see cref="ExecuteAsync"/> only after the operation is journaled as
/// started.
/// </summary>
public interface IToolHostClient
{
    /// <summary>Says what a session can run right now. Called once when a turn is admitted.</summary>
    ValueTask<ToolHostEnvironment> DescribeAsync(SessionId sessionId, WorkspaceId workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Runs one tool. Returns when the tool host has answered, whatever the status. When
    /// <paramref name="cancellationToken"/> is cancelled the tool host is told to stop and is given two seconds
    /// to answer with a receipt; after that its job is terminated and the call throws
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    /// <exception cref="Errors.ContainmentException">
    /// The tool host could not be started inside its tier: the call never left and nothing ran (only a launch raises it).
    /// </exception>
    /// <exception cref="Errors.Ag1Exception">The tool host ended or broke the protocol; nothing is known about the effect.</exception>
    ValueTask<ToolHostResult> ExecuteAsync(ToolHostCall call, IToolOutputSink output, CancellationToken cancellationToken);

    /// <summary>Computes the revision of a session's workspace in its read-only tier.</summary>
    ValueTask<WorkspaceRevision> GetWorkspaceRevisionAsync(
        SessionId sessionId,
        WorkspaceId workspaceId,
        WorkspaceRevisionMode mode,
        CancellationToken cancellationToken);

    /// <summary>
    /// The files of a session's workspace that match <paramref name="globs"/>, each with its digest, computed in its
    /// read-only tier (P4.4 contract 9; plan revision 39, V5).
    /// </summary>
    /// <exception cref="Errors.Ag1Exception">With the tool host's own code (<c>SourceTooLargeToCertify</c>, <c>IgnoreFileInvalid</c>, a refused glob), or <c>ToolHostFailed</c>.</exception>
    ValueTask<WorkspaceManifest> GetWorkspaceManifestAsync(
        SessionId sessionId,
        WorkspaceId workspaceId,
        IReadOnlyList<string> globs,
        CancellationToken cancellationToken);

    /// <summary>
    /// Pins, for the session, the programs named by <paramref name="programs"/>, each a bare file name ending in
    /// <c>.exe</c> or <c>.cmd</c>, found only inside the active toolchain grants (P4.4 contract 8; plan revision 45, R11).
    /// Returns those pinned, as <c>program:&lt;name&gt;</c>; a program in no grant is left out. A name pinned for a
    /// session is pinned again at each of its later admissions.
    /// </summary>
    ValueTask<IReadOnlyList<InterpreterIdentity>> PinProgramsAsync(
        SessionId sessionId,
        WorkspaceId workspaceId,
        IReadOnlyList<string> programs,
        CancellationToken cancellationToken);
}
