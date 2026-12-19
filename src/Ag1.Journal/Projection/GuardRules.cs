using Ag1.Contracts.Events;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules of the repetition guard (design spec P4.4 contract 12; plan revision 35,
/// design notes D7). Every call's result is observed; a call is blocked only when the guard's
/// last 64 records, within 120 s, hold its tool, arguments and target revision twice with the same result; a second
/// block in a goal that executes or verifies, while the first is still live (not cleared, within 120 s; audit of
/// 2026-12-02, G11), stalls it in the same batch. Nothing clears a record but a successful
/// mutation in the same batch, and the guard survives a restart because its records are journaled.
/// </summary>
internal static class GuardRules
{
    /// <summary>How many of the session's records the guard holds.</summary>
    public const int Records = 64;

    /// <summary>How long a record stays fresh.</summary>
    public static readonly TimeSpan Freshness = TimeSpan.FromSeconds(120);

    /// <summary>The longest tool name.</summary>
    public const int MaxTool = 64;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The repetition guard of");
        switch (payload)
        {
            case GuardObserved observed:
                RequireTool(observed.Tool);
                tables.Guard.Insert(new GuardObservationRow(
                    session.SessionId, context.Seq.Value, observed.Tool, observed.ArgsDigest, observed.TargetRevision, observed.ResultDigest,
                    context.OccurredUtc, Blocked: false, ClearedSeq: null));
                break;
            case GuardBlocked blocked:
                Block(blocked, session, context, tables);
                break;
            case GuardCleared cleared:
                if (!context.Replaying && !context.Batch.Mutated)
                {
                    throw Reject.Precondition("The repetition guard is cleared only in the batch of a successful mutation of its target.");
                }

                tables.Guard.Clear(session.SessionId, cleared.TargetRevision, context.Seq.Value);
                break;
        }
    }

    private static void Block(GuardBlocked blocked, SessionRow session, in EventContext context, JournalTables tables)
    {
        RequireTool(blocked.Tool);
        TimeSpan window = GuardObserved.WindowFor(blocked.Tool, Freshness);
        DateTimeOffset since = context.OccurredUtc - window;
        bool seenTwice = tables.Guard.Recent(session.SessionId)
            .Where(record => record.ObservedUtc >= since
                && string.Equals(record.Tool, blocked.Tool, StringComparison.Ordinal)
                && record.ArgsDigest == blocked.ArgsDigest
                && record.TargetRevision == blocked.TargetRevision)
            .GroupBy(static record => record.ResultDigest)
            .Any(static results => results.Count() >= 2);
        if (!seenTwice)
        {
            throw Reject.Precondition($"The repetition guard blocks a call of {blocked.Tool} only when its last {Records} records within {window.TotalSeconds:0} s hold it twice with the same result.");
        }

        tables.Guard.Insert(new GuardObservationRow(
            session.SessionId, context.Seq.Value, blocked.Tool, blocked.ArgsDigest, blocked.TargetRevision, ResultDigest: null,
            context.OccurredUtc, Blocked: true, ClearedSeq: null));
        if (tables.Goals.Active(session.SessionId) is not { } goal)
        {
            return;
        }

        // The stall is owed only while the goal's earlier block is still live (audit of 2026-12-02, G11): a block decays
        // when a change of its target clears it or it ages out of the guard's window. The count of the goal's blocks is
        // kept whole; a stall for Repetition still needs two of them.
        GoalRow counted = goal with { GuardBlocks = goal.GuardBlocks + 1, LastSeq = context.Seq };
        tables.Goals.Write(counted);
        if (counted.GuardBlocks >= StallRules.RepetitionBlocks
            && tables.References.LiveBlocks(session.SessionId, context.OccurredUtc, Freshness) >= StallRules.RepetitionBlocks
            && StallRules.CanStall(counted))
        {
            context.Batch.StallOwed(goal.GoalId, StallReason.Repetition);
        }
    }

    private static void RequireTool(string tool)
    {
        if (tool.Length is 0 or > MaxTool)
        {
            throw Reject.InvalidPayload($"The guard names a tool of 1 to {MaxTool} UTF-16 units.");
        }
    }
}
