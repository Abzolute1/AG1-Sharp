namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// New session with no pile of empty rows (the owner's of 2026-12-03): New session, Ctrl+N, the palette's New session and a folder's "New
/// session in this folder" open the session that has no message yet in the same place instead of making another. Nothing is deleted:
/// an empty session is opened again, and a chat with no message is simply not listed (<see cref="SessionItem.IsListed"/>).
/// </summary>
public static class BlankSessions
{
    /// <summary>
    /// The session New session opens again, from the Host's list in its order: a blank one that is not closed or archived, in
    /// <paramref name="workspaceId"/>'s folder, or a chat when it is null. The one open now when it is such a session, else the newest;
    /// null when there is none and a new one must be made.
    /// </summary>
    public static SessionItem? Reusable(IReadOnlyList<SessionItem> sessions, string? workspaceId, string? openId)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        SessionItem[] blank = [.. sessions.Where(session => session.IsBlank && !session.IsClosed && !session.Facts.Archived && (workspaceId is null ? session.IsChat : string.Equals(session.WorkspaceId, workspaceId, StringComparison.Ordinal)))];
        return blank.FirstOrDefault(session => string.Equals(session.SessionId, openId, StringComparison.Ordinal)) ?? blank.LastOrDefault();
    }
}
