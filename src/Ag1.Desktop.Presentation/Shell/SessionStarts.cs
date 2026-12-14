using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The shell's calls that start and end sessions (C16), each with what the sidebar says when the background service refuses: the
/// folders a new session can use, a new session and the list that shows it, and closing one. They hold no state; the shell shows
/// their results.
/// </summary>
internal static class SessionStarts
{
    /// <summary>The folders the background service has granted, and what the sidebar says of them; none and the reason when it refused.</summary>
    public static async Task<(IReadOnlyList<WorkspaceItem> Workspaces, string? Notice)> WorkspacesAsync(HostConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<WorkspaceItem> workspaces = await HostReads.WorkspacesAsync(connection, cancellationToken).ConfigureAwait(false);
            return (workspaces, workspaces.Count == 0 ? "No folder is granted yet: New session asks you to grant the AG1 Sharp folder in your profile" : null);
        }
        catch (HostCallException refused)
        {
            return ([], HostRefusals.Words(refused, "Your folders could not be listed."));
        }
    }

    /// <summary>Starts a session in <paramref name="workspaceId"/>, or a chat with no folder when null: its id and the list that shows it, or the reason it was refused.</summary>
    public static async Task<(string? Id, IReadOnlyList<SessionItem> Sessions, string? Notice)> CreateAsync(HostConnection connection, string? workspaceId, CancellationToken cancellationToken)
    {
        try
        {
            SessionInfoBody created = await connection.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspaceId is null ? null : WorkspaceId.Parse(workspaceId)), cancellationToken).ConfigureAwait(false);
            IReadOnlyList<SessionItem> sessions = await HostReads.SessionsAsync(connection, cancellationToken).ConfigureAwait(false);
            return (TypedId.Format(created.SessionId), sessions, null);
        }
        catch (HostCallException refused)
        {
            return (null, [], HostRefusals.Words(refused, "The session could not be started."));
        }
    }

    /// <summary>Closes <paramref name="sessionId"/>: null when it closed, else the reason it was refused.</summary>
    public static async Task<string?> CloseAsync(HostConnection connection, string sessionId, CancellationToken cancellationToken)
    {
        try
        {
            _ = await connection.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(SessionId.Parse(sessionId)), cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (HostCallException refused)
        {
            return HostRefusals.Words(refused, "The session was not closed.");
        }
    }
}
