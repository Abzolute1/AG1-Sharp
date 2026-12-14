using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// A child's tool hosts in a parallel step (parallel subagents of 2026-12-03): each call is made while the child holds the baton,
/// so calls start in the ring's order, and the baton is let go while the tool host works. Outside a step it is the tool host as is.
/// </summary>
internal sealed class TakingTurnsToolHost(IToolHostClient inner) : IToolHostClient
{
    public ValueTask<ToolHostEnvironment> DescribeAsync(SessionId sessionId, WorkspaceId workspaceId, CancellationToken cancellationToken) =>
        Taking(inner.DescribeAsync(sessionId, workspaceId, cancellationToken));

    public ValueTask<ToolHostResult> ExecuteAsync(ToolHostCall call, IToolOutputSink output, CancellationToken cancellationToken) =>
        Taking(inner.ExecuteAsync(call, output, cancellationToken));

    public ValueTask<WorkspaceRevision> GetWorkspaceRevisionAsync(SessionId sessionId, WorkspaceId workspaceId, WorkspaceRevisionMode mode, CancellationToken cancellationToken) =>
        Taking(inner.GetWorkspaceRevisionAsync(sessionId, workspaceId, mode, cancellationToken));

    public ValueTask<WorkspaceManifest> GetWorkspaceManifestAsync(SessionId sessionId, WorkspaceId workspaceId, IReadOnlyList<string> globs, CancellationToken cancellationToken) =>
        Taking(inner.GetWorkspaceManifestAsync(sessionId, workspaceId, globs, cancellationToken));

    public ValueTask<IReadOnlyList<InterpreterIdentity>> PinProgramsAsync(SessionId sessionId, WorkspaceId workspaceId, IReadOnlyList<string> programs, CancellationToken cancellationToken) =>
        Taking(inner.PinProgramsAsync(sessionId, workspaceId, programs, cancellationToken));

    /// <summary>
    /// The call, begun under the baton, awaited with the baton let go, even when it ended at once: whether a call ends at once is the
    /// tool host's affair, and the order of the step must not depend on it.
    /// </summary>
    private static ValueTask<T> Taking<T>(ValueTask<T> started) =>
        TurnTaking.Current is not { Holding: true } seat ? started : new ValueTask<T>(seat.AwaitAsync(started.AsTask()));
}
