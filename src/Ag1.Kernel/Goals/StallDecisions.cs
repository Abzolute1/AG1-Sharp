using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The owner's way out of a stall (P4.4 contracts 11 and 12; plan revision 47, design notes
/// B9 to B11): resuming a stalled goal, and reviewing the requests that never reported their usage. Each question is
/// built from the journal's records, refused before anybody is asked when the journal would refuse its answer, and
/// bound by <see cref="OwnerDecisionDigest"/> (D9).
/// </summary>
internal static class StallDecisions
{
    /// <summary>The most reservations one review covers: the journal's limit.</summary>
    public const int MaxReviewed = 100;

    /// <summary>
    /// The question of resuming the session's stalled or paused goal (B9), under <paramref name="limits"/> when they are given: its new
    /// limits, its spend kept (row D-P8-115). A goal paused at a limit of its budget resumes only with new limits.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalPhaseInvalid"/>: no goal is stalled or paused, or the journal would not let it resume.</exception>
    /// <exception cref="MalformedValueException">A new limit is below 1.</exception>
    public static (GoalRecord Goal, OwnerQuestion Question) Resume(SessionRecord record, TimeProvider time, GoalBudgets? limits = null)
    {
        GoalRecord goal = record.ActiveGoal is { Phase: GoalPhase.Stalled } stalled
            ? stalled
            : throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, record.ActiveGoal is { } other
                ? $"Goal {TypedId.Format(other.Id)} is {CognitionWord(other.Phase)}; only a stalled or paused goal is resumed."
                : $"Session {record.SessionId} has no goal to resume.");
        if (limits is not null && !GoalSpec.Sane(limits))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "Each new limit of a goal's budget is at least 1; leave one out to have no limit on it.");
        }

        StallReason? reason = goal.StallReason;
        int unresolved = goal.Ledger.Unresolved;
        long elapsed = BudgetGate.Elapsed(goal, time);
        BudgetLedger under = goal.Ledger.Copy();
        under.Limits = limits ?? under.Limits;

        // Exactly the journal's conditions (D7, D10): nobody is asked about an answer it would refuse.
        string? blocked = reason == StallReason.BudgetExhausted && limits is null ? "it paused at a limit of its budget; add more to it, or continue without limit"
            : under.Exhausted || under.OutOfTime(elapsed) ? "a limit of its budget is still reached; add more to it, or continue without limit"
            : (reason == StallReason.UsageUnresolved ? unresolved > 0 : unresolved > BudgetArithmetic.MaxUnresolved)
                ? $"{unresolved} model requests never reported their usage; review them first with 'ag1s budget resolve'"
            : null;
        if (blocked is not null)
        {
            throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Goal {TypedId.Format(goal.Id)} cannot resume: {blocked}.");
        }

        return (goal, new OwnerQuestion(
            ApprovalSubjects.GoalResume,
            OwnerDecisionDigest.Resume(goal.Id, ResumeReason(reason), limits is { } set ? (set.Tokens, set.WallClockMs, set.ToolCalls, set.ModelRequests) : null),
            record.PolicyRevision,
            [
                new("Decision", "resume: the goal executes again, and its stall signals start again"),
                new("Goal", GoalText.Named(goal.Id, goal.Started)),
                new(reason is null ? "Paused because" : "Stalled because", BudgetGate.Explain(reason)),
                new("Budget", BudgetGate.SpendLine(goal, elapsed)),
                .. limits is { } given ? [new ApprovalField("New limits", Describe(given))] : Array.Empty<ApprovalField>(),
                new("Unresolved requests", unresolved == 0 ? "none" : unresolved.ToString(CultureInfo.InvariantCulture)),
            ]));
    }

    /// <summary>The reason a resume's digest names, as the journal names it: the stall's, or <c>Paused</c> for the owner's pause.</summary>
    public static string ResumeReason(StallReason? reason) => reason?.ToString() ?? "Paused";

    /// <summary>New limits in words for the owner's question: each limit, or that it has none.</summary>
    public static string Describe(GoalBudgets limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return string.Join(
            ", ",
            limits.LimitsTokens ? limits.Tokens.ToString("N0", CultureInfo.InvariantCulture) + " tokens" : "tokens: no limit",
            limits.LimitsTime ? FormattableString.Invariant($"{limits.WallClockMs / 60_000} minutes of work") : "time: no limit",
            limits.LimitsToolCalls ? limits.ToolCalls.ToString("N0", CultureInfo.InvariantCulture) + " tool calls" : "tool calls: no limit",
            limits.LimitsRequests ? limits.ModelRequests.ToString("N0", CultureInfo.InvariantCulture) + " model requests" : "model requests: no limit");
    }

    /// <summary>The question of reviewing the goal's unresolved reservations, at most <see cref="MaxReviewed"/> (B10).</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalPhaseInvalid"/>: there is no goal, or nothing to review.</exception>
    public static (GoalRecord Goal, IReadOnlyList<ReservationId> Reviewed, OwnerQuestion Question) Resolve(SessionRecord record)
    {
        GoalRecord goal = record.ActiveGoal ?? throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Session {record.SessionId} has no goal whose budget to review.");
        BudgetReserved[] unresolved = [.. goal.Ledger.UnresolvedReservations.Take(MaxReviewed)];
        if (unresolved.Length == 0)
        {
            throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Goal {TypedId.Format(goal.Id)} has no unresolved reservation to review.");
        }

        ReservationId[] ids = [.. unresolved.Select(static reserved => reserved.ReservationId)];
        return (goal, ids, new OwnerQuestion(
            ApprovalSubjects.BudgetResolve,
            OwnerDecisionDigest.Resolve(goal.Id, ids),
            record.PolicyRevision,
            [
                new("Decision", "review: these stay charged in full; nothing is refunded"),
                new("Goal", GoalText.Named(goal.Id, goal.Started)),
                new("Reservations", string.Join("\n", unresolved.Select(Describe))),
            ]));
    }

    private static string Describe(BudgetReserved reserved) => reserved.Kind == BudgetKind.ModelRequest
        ? FormattableString.Invariant($"{TypedId.Format(reserved.ReservationId)}: a model request of turn {TypedId.Format(reserved.TurnId!.Value)}, {reserved.Tokens} tokens charged")
        : FormattableString.Invariant($"{TypedId.Format(reserved.ReservationId)}: tool call {TypedId.Format(reserved.OperationId!.Value)}, one call charged");

    private static string CognitionWord(GoalPhase phase) => Execution.CognitionJson.Word(phase);
}
