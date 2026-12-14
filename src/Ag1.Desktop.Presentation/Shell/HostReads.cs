using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// What the shell reads from the Host and which events ask for it again (P6.4 contracts 1 and 2), moved out of the shell's view
/// model so that each stays within the source scan's bound. Every answer is the Host's (C3).
/// </summary>
internal static class HostReads
{
    /// <summary>Error codes after which the journal may have stopped writing, so that <c>host.status</c> is read again (audit J1, J4).</summary>
    internal static readonly string[] JournalCodes = ["AG1-JRN-003", "AG1-JRN-023"];

    /// <summary>The sessions the Host lists, in its order, each named by its workspace.</summary>
    internal static async Task<IReadOnlyList<SessionItem>> SessionsAsync(HostConnection connection, CancellationToken cancellationToken)
    {
        // Archived sessions are listed too: the sidebar keeps them under Archived, to be restored.
        SessionListBody listed = await connection.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody(IncludeArchived: true), cancellationToken).ConfigureAwait(false);
        IReadOnlyList<WorkspaceItem> workspaces = await WorkspacesAsync(connection, cancellationToken).ConfigureAwait(false);
        return [.. listed.Sessions.Select(session =>
        {
            WorkspaceItem? workspace = workspaces.FirstOrDefault(one => string.Equals(one.WorkspaceId, TypedId.Format(session.WorkspaceId), StringComparison.Ordinal));
            return new SessionItem(
                TypedId.Format(session.SessionId),
                TypedId.Format(session.WorkspaceId),
                session.State,
                session.Tainted,
                session.Mode,
                session.Run ?? SessionRunStates.Idle,
                workspace is null ? string.Empty : IsChatFolder(workspace.RootPath) ? "Chats" : workspace.Name,
                session.Title,
                session.LastActivityUtc,
                workspace?.RootPath ?? string.Empty,
                new SessionLabels(session.Pinned == true, session.Archived == true, session.Busy == true, session.Asking == true, session.Renamed == true, session.Agents ?? 0, session.AgentsRunning ?? 0, session.Ultra == true, session.Repository == true, session.Branch, session.Goal));
        })];
    }

    /// <summary>
    /// Whether <paramref name="path"/> is the app's own chat folder, <c>%USERPROFILE%\AG1 Sharp</c>, where New session starts a chat: its
    /// sessions are listed under "Chats".
    /// </summary>
    internal static bool IsChatFolder(string path)
    {
        if (path.Length == 0)
        {
            return false;
        }

        string chats = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AG1 Sharp");
        return string.Equals(path.TrimEnd('\\', '/'), chats, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The workspaces the Host has granted.</summary>
    internal static async Task<IReadOnlyList<WorkspaceItem>> WorkspacesAsync(HostConnection connection, CancellationToken cancellationToken)
    {
        WorkspaceListBody listed = await connection.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        return [.. listed.Workspaces.Select(static workspace => new WorkspaceItem(TypedId.Format(workspace.WorkspaceId), workspace.RootPath))];
    }

    /// <summary>The Host's status now.</summary>
    internal static Task<HostStatusBody> StatusAsync(HostConnection connection, CancellationToken cancellationToken) =>
        connection.CallAsync<EmptyBody, HostStatusBody>(UiMethods.HostStatus, new EmptyBody(), cancellationToken);

    /// <summary>Whether an event asks for the list again: a session's event, or a resync after dropped deltas (contract 2).</summary>
    internal static bool AsksForTheList(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        // A question shown makes its session need approval with no journal event at that moment: the journal's approval.requested is
        // written before the Host holds the question open, so a list read on it alone may miss it (audit J7, P7).
        if (envelope.Method is UiMethods.Resync or UiMethods.ApprovalRequested or SessionMethods.Changed or AgentMethods.Changed)
        {
            return true;
        }

        if (!string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal))
        {
            return false;
        }

        string type = IpcBody.Decode<JournalEventBody>(envelope.Body).Type;
        return type.StartsWith("session.", StringComparison.Ordinal) || type.StartsWith("goal.", StringComparison.Ordinal) || type.StartsWith("workspace.", StringComparison.Ordinal)
            || type.StartsWith("approval.", StringComparison.Ordinal)
            || string.Equals(type, EventTypes.TurnStarted, StringComparison.Ordinal) || string.Equals(type, EventTypes.TurnEnded, StringComparison.Ordinal);
    }

    /// <summary>Whether an event changes the workspaces (C30): one of the journal's <c>workspace.*</c> or <c>toolchain.*</c> events.</summary>
    internal static bool WorkspaceEvent(Envelope envelope) =>
        string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal)
        && IpcBody.Decode<JournalEventBody>(envelope.Body).Type is { } type
        && (type.StartsWith("workspace.", StringComparison.Ordinal) || type.StartsWith("toolchain.", StringComparison.Ordinal));

    /// <summary>Whether an event ends a turn, after which a folder of mockups may have new ones (plan revision 177).</summary>
    internal static bool TurnEnded(Envelope envelope) =>
        string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal)
        && string.Equals(IpcBody.Decode<JournalEventBody>(envelope.Body).Type, EventTypes.TurnEnded, StringComparison.Ordinal);

    /// <summary>Whether an event says the journal writes again after a storage failure (audit J4), so that the status is read again.</summary>
    internal static bool JournalRecovered(Envelope envelope) =>
        string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal)
        && string.Equals(IpcBody.Decode<JournalEventBody>(envelope.Body).Type, EventTypes.JournalRecoveryCompleted, StringComparison.Ordinal);
}
