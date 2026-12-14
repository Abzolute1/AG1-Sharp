using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules of a summarising compaction, rung R7 (design spec P4.4 contract 13; plan revision 35,
/// design notes D13). One compaction of a session is reserved at a time, and while it is the
/// session starts no turn. The reservation captures the stream version at its own event; the activation is a batch
/// appended with exactly that version expected, so nothing else entered the stream in between, under the session's
/// policy, with a summary artifact of the session and a cut that keeps every message after it and never keeps a tool
/// result whose call it summarised. The activation records rung R7 for every message it covers. Recovery abandons a
/// reservation that an earlier writer left.
/// </summary>
internal static class CompactionRules
{
    /// <summary>The longest profile id and abandonment reason, in UTF-16 units.</summary>
    public const int MaxText = 600;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case CompactionReserved reserved:
                Reserve(reserved, session, context, tables);
                break;
            case CompactionActivated activated:
                Activate(activated, session, context, tables);
                break;
            case CompactionAbandoned abandoned:
                if (abandoned.Reason.Length is 0 or > MaxText)
                {
                    throw Reject.InvalidPayload($"An abandoned compaction says why, in 1 to {MaxText} UTF-16 units.");
                }

                CompactionRow open = LoadReserved(abandoned.CompactionId, session, tables);
                tables.Compactions.Write(open with { State = CompactionState.Abandoned, Reason = abandoned.Reason, ClosedSeq = context.Seq });
                break;
        }
    }

    /// <summary>Refuses a turn while a compaction of the session is reserved: the session admits no new turn.</summary>
    public static void RequireNoneReserved(SessionRow session, JournalTables tables)
    {
        if (tables.Compactions.FindReserved(session.SessionId) is { } open)
        {
            throw Reject.Precondition($"Session {session.SessionId} is compacting ({open.CompactionId}); it starts no turn until the compaction is activated or abandoned.");
        }
    }

    private static void Reserve(CompactionReserved reserved, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "A compaction cannot be reserved while");
        if (tables.Compactions.Find(reserved.CompactionId) is not null)
        {
            throw Reject.AlreadyExists($"Compaction {reserved.CompactionId}");
        }

        RequireNoneReserved(session, tables);
        if (reserved.ProfileId.Length is 0 or > MaxText)
        {
            throw Reject.InvalidPayload($"A compaction names its model profile in 1 to {MaxText} UTF-16 units.");
        }

        if (reserved.StreamVersion != context.StreamVersion || reserved.PolicyRevision != session.PolicyRevision)
        {
            throw Reject.Precondition($"A compaction captures the stream version of its own event, {context.StreamVersion}, and the session's policy revision.");
        }

        tables.Compactions.Write(new CompactionRow(
            reserved.CompactionId, session.SessionId, CompactionState.Held, reserved.StreamVersion, reserved.PolicyRevision, reserved.ProfileId,
            reserved.PromptDigest, SummaryRef: null, CutSeq: null, KeptFromSeq: null, Reason: null, context.Seq, ClosedSeq: null));
    }

    private static void Activate(CompactionActivated activated, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "A compaction cannot be activated while");
        CompactionRow open = LoadReserved(activated.CompactionId, session, tables);
        if (!context.Replaying && context.Batch.ExpectedVersion != open.StreamVersion)
        {
            throw Reject.Precondition($"Compaction {open.CompactionId} is activated in a batch that expects the stream version it captured, {open.StreamVersion}: nothing may enter the stream in between.");
        }

        if (session.PolicyRevision != open.PolicyRevision)
        {
            throw Reject.Precondition($"The policy of session {session.SessionId} changed since compaction {open.CompactionId} was reserved; it is abandoned, not activated.");
        }

        if (tables.Artifacts.Find(activated.SummaryRef)?.SessionId != session.SessionId)
        {
            throw Reject.NotFound($"Artifact {activated.SummaryRef} of session {session.SessionId}");
        }

        // The archive of what the summary stands for (audit 2026-12-02, X4), when the activation names one, is the session's own.
        if (activated.TrajectoryRef is { } trajectory && tables.Artifacts.Find(trajectory)?.SessionId != session.SessionId)
        {
            throw Reject.NotFound($"Artifact {trajectory} of session {session.SessionId}");
        }

        if (activated.CutSeq < 1 || activated.KeptFromSeq != activated.CutSeq + 1 || activated.KeptFromSeq > session.ContextMessages)
        {
            throw Reject.InvalidPayload($"A compaction covers messages 1 to its cut and keeps every message after it, at least one of the {session.ContextMessages} recorded.");
        }

        if (!context.Replaying && tables.Messages.IsToolResult(session.SessionId, activated.KeptFromSeq))
        {
            throw Reject.Precondition($"Message {activated.KeptFromSeq} is a tool result: the cut would keep it apart from its call.");
        }

        // The user's message of the current turn may stand verbatim after the summary (audit 2026-12-02, V7): one the cut covers, a user's.
        if (activated.PinnedSeq is { } pinned && (pinned < 1 || pinned > activated.CutSeq || (!context.Replaying && !tables.Messages.IsUserMessage(session.SessionId, pinned))))
        {
            throw Reject.InvalidPayload($"A compaction pins a user's message it covers; message {pinned} is not one.");
        }

        for (long message = 1; message <= activated.CutSeq; message++)
        {
            if (message != activated.PinnedSeq && tables.Ledger.CurrentRung(session.SessionId, message, session.LedgerSeq) < Rung.Summarised)
            {
                tables.Ledger.Insert(new LedgerRow(session.SessionId, message, context.Seq, Rung.Summarised, StubDigest: null, activated.SummaryRef));
            }
        }

        context.Batch.CompactionWasActivated();
        tables.Compactions.Write(open with
        {
            State = CompactionState.Activated,
            SummaryRef = activated.SummaryRef,
            CutSeq = activated.CutSeq,
            KeptFromSeq = activated.KeptFromSeq,
            ClosedSeq = context.Seq,
        });
    }

    private static CompactionRow LoadReserved(CompactionId id, SessionRow session, JournalTables tables)
    {
        CompactionRow compaction = tables.Compactions.Find(id) is { } found && found.SessionId == session.SessionId
            ? found
            : throw Reject.NotFound($"Compaction {id} of session {session.SessionId}");
        return compaction.State == CompactionState.Held
            ? compaction
            : throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: compaction {id} is {compaction.State}; only a reserved one is activated or abandoned.");
    }
}
