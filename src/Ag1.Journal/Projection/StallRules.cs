using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The stall signal and <c>goal.stalled</c> (design spec P4.4 contracts 11 and 12; plan revision 35,
/// design notes D7 and D10). A turn of a session with an active goal that ended normally and ran a
/// tool call ends with its stall triple; any other ends without one (audit 2026-12-02 G10), as one recovery interrupted
/// does. The journal counts how many turns in a row ended with the same triple, and a
/// goal that executes or verifies and reaches three stalls in the same batch, so the signal cannot be ignored. A
/// goal stalls only for a reason its tables hold, and a stall answers every stall condition of the goal in its batch.
/// </summary>
internal static class StallRules
{
    /// <summary>How many turns in a row ending with the same triple stall a goal.</summary>
    public const int NoProgressTurns = 3;

    /// <summary>How many calls the repetition guard blocks in a goal before it stalls.</summary>
    public const int RepetitionBlocks = 2;

    /// <summary>Every goal that executes or verifies, so can stall, of a session that is not closed: what recovery may stall.</summary>
    public static List<GoalRow> ListStallable(JournalTables tables) =>
        [.. tables.Goals.ListAll().Where(goal => CanStall(goal) && tables.Sessions.Find(goal.SessionId)?.State is not (null or SessionState.Closed))];

    /// <summary>Whether the goal is in a phase that stalls: executing or verifying.</summary>
    public static bool CanStall(GoalRow goal) => goal.Phase is GoalPhase.Executing or GoalPhase.Verifying;

    /// <summary>
    /// Called for every <c>turn.ended</c>: counts the triple against the session's active goal. A turn of a session
    /// with no active goal carries no triple; one of a goal that carries none leaves the count as it was.
    /// </summary>
    public static void OnTurnEnded(TurnEnded ended, SessionRow session, in EventContext context, JournalTables tables)
    {
        bool any = ended.SourceRevision is not null || ended.VerificationStatus is not null || ended.Progress is not null;
        bool all = ended.SourceRevision is not null && ended.VerificationStatus is not null && ended.Progress is not null;
        if (any && !all)
        {
            throw Reject.InvalidPayload("A stall triple has all three parts or none.");
        }

        if (tables.Goals.Active(session.SessionId) is not { } goal)
        {
            if (any)
            {
                throw Reject.InvalidPayload($"Turn {ended.TurnId} carries a stall triple, but session {session.SessionId} has no active goal.");
            }

            return;
        }

        if (!all)
        {
            // A turn that says nothing of progress leaves the count as it was: one recovery interrupted, and one the Kernel does
            // not count, since it did not end normally with a tool call run (audit 2026-12-02 G10).
            return;
        }

        Sha256Digest triple = Combine(ended.SourceRevision!.Value, ended.VerificationStatus!.Value, ended.Progress!.Value);
        int count = goal.StallTriple == triple ? goal.StallCount + 1 : 1;
        tables.Goals.Write(goal with { StallTriple = triple, StallCount = count, LastSeq = context.Seq });
        if (count >= NoProgressTurns && CanStall(goal))
        {
            context.Batch.StallOwed(goal.GoalId, StallReason.NoProgress);
        }
    }

    /// <summary><c>goal.stalled</c>: an executing or verifying goal stops, for a reason its tables hold.</summary>
    public static void Stall(GoalStalled stalled, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (session.State == SessionState.Closed)
        {
            throw Reject.Precondition($"Session {session.SessionId} is closed.");
        }

        GoalRow goal = GoalRules.Load(stalled.GoalId, session, tables);
        if (!CanStall(goal))
        {
            throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: goal {goal.GoalId} is {goal.Phase}; only an executing or verifying goal stalls.");
        }

        bool holds = stalled.Reason switch
        {
            StallReason.NoProgress => goal.StallCount >= NoProgressTurns,
            StallReason.Repetition => goal.GuardBlocks >= RepetitionBlocks,
            StallReason.BudgetExhausted => BudgetRules.Exhausted(goal, tables) || BudgetRules.OutOfTime(goal, context, tables) || BudgetRules.Short(goal, stalled.Needed, tables),
            StallReason.UsageUnresolved => tables.Budget.CountUnresolved(goal.GoalId) > BudgetArithmetic.MaxUnresolved,
            _ => throw Reject.InvalidPayload("A goal stalls for a reason."),
        };
        if (!holds)
        {
            throw Reject.Precondition($"Goal {goal.GoalId} cannot stall for {stalled.Reason}: its tables do not hold it.");
        }

        tables.Goals.Write(goal with { Phase = GoalPhase.Stalled, StallReason = stalled.Reason, LastSeq = context.Seq });
        context.Batch.StallApplied(goal.GoalId);
    }

    /// <summary>
    /// <c>goal.paused</c> (schema 13, row D-P8-115): the owner paused an executing or verifying goal. It is stalled with no reason, so
    /// that it waits as a stalled goal waits, reserves nothing, and is resumed or cancelled as one is.
    /// </summary>
    public static void Pause(GoalPaused paused, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "A goal cannot be paused while");
        GoalRow goal = GoalRules.Load(paused.GoalId, session, tables);
        if (!CanStall(goal))
        {
            throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: goal {goal.GoalId} is {goal.Phase}; only an executing or verifying goal is paused.");
        }

        tables.Goals.Write(goal with { Phase = GoalPhase.Stalled, StallReason = null, LastSeq = context.Seq });
    }

    /// <summary>The digest the journal keeps of a triple: SHA-256 of its three parts in order.</summary>
    private static Sha256Digest Combine(Sha256Digest source, Sha256Digest verification, Sha256Digest progress)
    {
        const int Size = Sha256Digest.ByteLength;
        Span<byte> parts = stackalloc byte[3 * Size];
        source.CopyTo(parts[..Size]);
        verification.CopyTo(parts.Slice(Size, Size));
        progress.CopyTo(parts[(2 * Size)..]);
        return Sha256Digest.Compute(parts);
    }
}
