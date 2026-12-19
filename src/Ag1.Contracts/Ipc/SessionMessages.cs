using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The session housekeeping a client needs (desktop of 2026-12-03): a session's own title, pinned, archived and deleted. They are
/// the owner's labels, kept by the Host beside the journal; the journal itself keeps every event of the session.
/// </summary>
public static class SessionMethods
{
    /// <summary>Gives a session its own title, or with an empty one goes back to the title its first prompt gives it.</summary>
    public const string Rename = "session.rename";

    /// <summary>Pins a session to the top of the list, or unpins it.</summary>
    public const string Pin = "session.pin";

    /// <summary>Archives a session: it leaves the default list and is listed only when asked for. Restored with <c>archived: false</c>.</summary>
    public const string Archive = "session.archive";

    /// <summary>
    /// Owner only: deletes a session. It is closed, leaves every list for good and is marked deleted; what is physically removed is
    /// the journal's to decide, by its retention setting, and the answer says so.
    /// </summary>
    public const string Delete = "session.delete";

    /// <summary>
    /// Event: a session's labels changed, or it was deleted (sent to every subscriber; not durable). A client reads
    /// <c>session.list</c> again.
    /// </summary>
    public const string Changed = "session.changed";

    /// <summary>
    /// Owner only, read-only (2026-12-10): a page of one session's journal events in stream order, as <c>journal.read</c> gives events,
    /// without reading every other stream's: what <c>ag1s session timeline</c> and <c>ag1s context explain</c> read a run from.
    /// </summary>
    public const string Events = "session.events";

    /// <summary>
    /// Owner only (2026-12-10): the connection attends the session (<c>SessionRefBody</c>, answered with <c>EmptyBody</c>), as
    /// <c>session.resume</c> makes it attend, so that the session's questions are put to it and it can answer them, and is shown those
    /// that are open; nothing else changes, and the session is not asked anything, so it answers at once while a turn runs. What
    /// <c>ag1s plan show|accept|reject</c> attend a session with.
    /// </summary>
    public const string Attend = "session.attend";
}

/// <summary><c>session.events</c>: at most <paramref name="Max"/> events of the session after its stream position <paramref name="AfterStreamSeq"/>.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="AfterStreamSeq">The stream position after which the page starts; 0 for the first event.</param>
/// <param name="Max">The most events of the page, 1 to <see cref="SessionEventsBody.MostEvents"/>.</param>
public sealed record SessionEventsReadBody(SessionId SessionId, long AfterStreamSeq = 0, int Max = SessionEventsBody.MostEvents);

/// <summary>The answer to <c>session.events</c>.</summary>
/// <param name="Events">The events, in stream order; each one's <c>streamSeq</c> is where the next page may start.</param>
/// <param name="More">True when the page is full, so that more may follow: read again after the last event's <c>streamSeq</c>.</param>
public sealed record SessionEventsBody(IReadOnlyList<JournalEventBody> Events, bool More)
{
    /// <summary>The most events one page gives.</summary>
    public const int MostEvents = 1_024;
}

/// <summary><c>session.list</c>'s request.</summary>
/// <param name="IncludeArchived">True to list the archived sessions too; deleted ones are never listed.</param>
/// <param name="Waiting">
/// True (2026-12-11) to be told, in each session's <c>waiting</c> and <c>waitingFor</c>, what of it waits for the owner's answer. Asked for, so
/// that a client that does not ask, as every client before, is answered with the same members as before; an older Host refuses the member.
/// </param>
public sealed record SessionListRequestBody(bool? IncludeArchived = null, bool? Waiting = null);

/// <summary><c>session.rename</c>.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Title">Its title, at most 80 characters; empty to go back to the title its first prompt gives it.</param>
public sealed record SessionRenameBody(SessionId SessionId, string Title);

/// <summary><c>session.pin</c>.</summary>
public sealed record SessionPinBody(SessionId SessionId, bool Pinned);

/// <summary><c>session.archive</c>.</summary>
public sealed record SessionArchiveBody(SessionId SessionId, bool Archived);

/// <summary>The answer to <c>session.delete</c>.</summary>
/// <param name="SessionId">The session, now deleted.</param>
/// <param name="Closed">Whether it was open and was closed first.</param>
/// <param name="Note">What was removed and what stays, for a person to read.</param>
public sealed record SessionDeleteResultBody(SessionId SessionId, bool Closed, string Note);

/// <summary>The event <c>session.changed</c>.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Deleted">True when it was deleted; absent otherwise.</param>
public sealed record SessionChangedBody(SessionId SessionId, bool? Deleted = null);

/// <summary>The answer to <c>turn.stop</c>.</summary>
/// <param name="Stopped">Whether a turn ran and was told to stop; it ends as cancelled.</param>
public sealed record TurnStopResultBody(bool Stopped);

/// <summary>Plain owner text for one running turn. Never starts or cancels a turn and carries no attachment or approval.</summary>
/// <param name="SessionId">The chat that is on screen.</param>
/// <param name="TurnId">Its running turn at the time of sending.</param>
/// <param name="Text">What to say before the next request.</param>
public sealed record TurnSteerBody(SessionId SessionId, TurnId TurnId, string Text);

/// <summary>Whether the Host durably recorded the update. A turn ending beforehand leaves it unsent.</summary>
/// <param name="Recorded">True once in the journal, even if a later request fails.</param>
public sealed record TurnSteerResultBody(bool Recorded);
