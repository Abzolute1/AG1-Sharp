using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Host.Pipes;
using Ag1.Journal;
using Ag1.Journal.Rows;
using Ag1.Kernel.Sessions;

namespace Ag1.Host.Control;

/// <summary>
/// The access level of a running session and the folder of a chat with no folder (2026-12-03, <see cref="AccessLevels"/>).
/// A session's level is changed by <c>session.mode.set</c>: the Host appends <c>session.mode_changed</c> to the session's stream
/// itself, so that it counts from the session's next action even while a turn runs (the turn takes it in at its next append,
/// as it takes in any event another writer appended); a level looser than the policy's asks the owner first, under the same
/// rule the journal applies at a session's creation (B-P3-07).
/// </summary>
internal sealed class AccessRequests
{
    private readonly HostControl _control;
    private readonly IWorkspaceGrantStore _grants;
    private readonly JournalReader _reader;

    public AccessRequests(HostControl control, IWorkspaceGrantStore grants, JournalReader reader)
    {
        _control = control;
        _grants = grants;
        _reader = reader;
    }

    /// <summary>
    /// Sets <paramref name="sessionId"/>'s own level to <paramref name="mode"/>, or back to the policy's with null; answers with
    /// the session as the journal then describes it. Setting the level it has changes nothing and asks nothing.
    /// </summary>
    /// <exception cref="Ag1Exception">No such session, a closed or a subagent's session, a looser level from an automation connection, or the owner said no.</exception>
    public async Task<SessionInfoBody> SetModeAsync(ClientConnection from, SessionId sessionId, SessionMode? mode, CancellationToken cancellationToken)
    {
        SessionRow session = await _reader.FindSessionAsync(sessionId, cancellationToken).ConfigureAwait(false)
            ?? throw new Ag1Exception(ErrorCodes.EntityNotFound, $"There is no session {sessionId}.");
        if (session.State == SessionState.Closed || session.ParentSessionId is not null)
        {
            throw new Ag1Exception(ErrorCodes.SessionNotActive, "The access of a closed session, or of a helper session, cannot be changed.");
        }

        if (session.Mode == mode)
        {
            return Describe(session);
        }

        PolicyDocument policy = await PolicyStore.ReadAsync(_reader, cancellationToken).ConfigureAwait(false);
        ApprovalId? approval = mode is { } wanted && SessionModes.IsLooser(wanted, policy.Mode)
            ? await AskAsync(from, session, wanted, policy, cancellationToken).ConfigureAwait(false)
            : null;
        await _control.AppendAsync(StreamId.ForSession(sessionId), [new SessionModeChanged(mode, approval)], cancellationToken).ConfigureAwait(false);
        return Describe(await _reader.FindSessionAsync(sessionId, cancellationToken).ConfigureAwait(false) ?? session);
    }

    /// <summary>
    /// The workspace of a chat with no folder (2026-12-03): the Host's own folder, made when missing and granted on its first use
    /// through <paramref name="grant"/>, which asks only where granting asks (in locked down). Only an owner's connection sets it
    /// up; an automation connection uses it once it is.
    /// </summary>
    /// <exception cref="Ag1Exception"><c>AG1-IPC-004</c>: the folder is not set up yet and the connection is not an owner's.</exception>
    public async Task<WorkspaceId> HomeAsync(ClientConnection from, string home, Func<string, CancellationToken, Task<WorkspaceInfoBody>> grant, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(home);
        string wanted = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));
        IReadOnlyList<WorkspaceGrant> granted = await _grants.ListAsync(cancellationToken).ConfigureAwait(false);
        if (granted.FirstOrDefault(one => string.Equals(Path.TrimEndingDirectorySeparator(one.RootPath), wanted, StringComparison.OrdinalIgnoreCase)) is { } found)
        {
            return found.WorkspaceId;
        }

        if (!from.IsOwner)
        {
            throw new Ag1Exception(ErrorCodes.RoleNotPermitted, $"A chat with no folder works in '{wanted}', which only the owner's window sets up; open AG1 Sharp once, or name a granted workspace.");
        }

        return (await grant(wanted, cancellationToken).ConfigureAwait(false)).WorkspaceId;
    }

    private static SessionInfoBody Describe(SessionRow row) =>
        new(row.SessionId, row.WorkspaceId, UiMessages.StateName(row.State), row.Tainted, row.Mode is { } own ? UiMessages.ModeName(own) : null);

    /// <summary>The owner's yes to a level looser than the policy's, spent alone on the workspace's stream, as at a session's creation.</summary>
    private async Task<ApprovalId> AskAsync(ClientConnection from, SessionRow session, SessionMode mode, PolicyDocument policy, CancellationToken cancellationToken)
    {
        if (!from.IsOwner)
        {
            throw new Ag1Exception(
                ErrorCodes.RoleNotPermitted,
                $"Only the owner can give a session more access than the default ({SessionModes.Label(mode)} over {SessionModes.Label(policy.Mode)}); this connection is {from.Role}.");
        }

        WorkspaceGrant grant = await _grants.FindAsync(session.WorkspaceId, cancellationToken).ConfigureAwait(false)
            ?? throw new Ag1Exception(ErrorCodes.EntityNotFound, $"The folder of session {session.SessionId} is no longer granted.");
        var action = new ControlAction(
            ApprovalSubjects.SessionMode,
            StreamId.ForWorkspace(session.WorkspaceId),
            ControlDigests.ModeForSession(session.SessionId, session.WorkspaceId, mode, policy.Revision),
            policy.Revision,
            [
                new ApprovalField("Access", $"{SessionModes.Label(mode)} for this session; the default stays {SessionModes.Label(policy.Mode)}"),
                new ApprovalField("Allows", ControlRequests.Allows(mode)),
                new ApprovalField("Folder", grant.RootPath),
                new ApprovalField("Session", session.SessionId.ToString(), Detail: true),
            ]);
        ControlConsumption approved = await _control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            await _control.ConsumeAloneAsync(action.Stream, approved, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException)
        {
            await _control.AbandonAsync(action.Stream, approved, VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }

        return approved.ApprovalId;
    }
}
