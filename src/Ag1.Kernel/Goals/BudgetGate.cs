using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The ledger's decisions before a model request or a tool call of a goal (plan revision 47,
/// design notes B3, B5, R1, R2, R4, R5): whether the goal is stalled, whether its time ran
/// out, which class a request reserves, and whether only verification remains.
/// </summary>
internal static class BudgetGate
{
    /// <summary>
    /// The milliseconds of <paramref name="goal"/>'s wall-clock budget spent by now (B6): only while the Host ran and its session was
    /// at work (plan departure of 2026-12-03). A session at work now has written its last event in this epoch, since a restart ends
    /// every open turn in the next one.
    /// </summary>
    public static long Elapsed(GoalRecord goal, TimeProvider time) => goal.Clock.ElapsedMs(time.GetUtcNow(), goal.Clock.LastEpoch);

    /// <summary>F-6: whether the session's goal at work keeps what is left for verification (B5).</summary>
    public static bool OnlyVerificationRemains(SessionRecord record, TimeProvider time) =>
        record.ActiveGoal is { } goal && BudgetLedger.AtWork(goal.Phase) && goal.Ledger.OnlyVerificationRemains(Elapsed(goal, time));

    /// <summary>
    /// The session's goal when it is stalled, after stalling it <c>BudgetExhausted</c> when its time or spend is at a
    /// limit (R4); null when the goal may go on, or there is none.
    /// </summary>
    public static async Task<GoalRecord?> StalledAsync(SessionJournal journal, TimeProvider time)
    {
        if (journal.Record.ActiveGoal is not { } goal)
        {
            return null;
        }

        if (goal.Phase == GoalPhase.Stalled)
        {
            return goal;
        }

        if (BudgetLedger.CanStall(goal.Phase) && (goal.Ledger.Exhausted || goal.Ledger.OutOfTime(Elapsed(goal, time))))
        {
            await journal.AppendAsync(new GoalStalled(goal.Id, StallReason.BudgetExhausted)).ConfigureAwait(false);
            return goal;
        }

        return null;
    }

    /// <summary>The error of a goal that is stalled: nothing more runs for it (R1).</summary>
    public static Ag1Exception Stalled(GoalRecord goal) => new(ErrorCodes.GoalStalled, StalledMessage(goal));

    /// <summary>A tool call of a stalled goal: one read-only operation that starts nothing and fails with the stall (R1).</summary>
    public static OperationRequest Refused(Contracts.Tools.PreparedToolCall prepared, string callId, GoalRecord goal) =>
        Refused(prepared, callId, new ToolException(ErrorCodes.GoalStalled, StalledMessage(goal)));

    /// <summary>A call refused before it runs: one read-only operation <c>&lt;tool&gt;.refused</c> that starts nothing and fails with <paramref name="refusal"/>.</summary>
    public static OperationRequest Refused(Contracts.Tools.PreparedToolCall prepared, string callId, ToolException refusal) => new(
        prepared.Entry.Name + ".refused",
        prepared.Entry,
        callId,
        prepared.ArgsCanonical,
        ToolEffect.Read,
        Domain.Containment.ContainmentTier.ReadOnly,
        MutatesWorkspace: false,
        prepared.Entry.TimeoutMsDefault,
        prepared.RuleArguments,
        Target: null,
        Describe: static () => [])
    {
        Refusal = refusal,
    };

    /// <summary>Why nothing more runs: a goal the owner paused, or one paused at a limit, is called paused (row D-P8-115); others stalled.</summary>
    private static string StalledMessage(GoalRecord goal) =>
        $"Goal {TypedId.Format(goal.Id)} is {(goal.Paused || goal.StallReason == StallReason.BudgetExhausted ? "paused" : "stalled")} ({Why(goal)}); nothing more runs for it until the user resumes it or cancels it.";

    /// <summary>
    /// The reservation of a model request as <see cref="Request"/> makes it; when what is left of the goal's tokens cannot pay for it,
    /// the goal, executing or verifying, pauses at its limit instead (row D-P8-115): <c>goal.stalled</c> for its spent budget, with what
    /// the request needed, and the stall's error.
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalStalled"/> once it paused; <see cref="ErrorCodes.GoalBudgetExhausted"/> otherwise.</exception>
    public static async Task<BudgetReserved?> RequestOrPauseAsync(SessionJournal journal, KernelPorts ports, TurnId turn, long estimatedInput, long maximumOutput)
    {
        try
        {
            return Request(journal.Record, ports, turn, estimatedInput, maximumOutput);
        }
        catch (Ag1Exception unaffordable) when (unaffordable.Code == ErrorCodes.GoalBudgetExhausted && journal.Record.ActiveGoal is { } goal && BudgetLedger.CanStall(goal.Phase))
        {
            await journal.AppendAsync(new GoalStalled(goal.Id, StallReason.BudgetExhausted, Needed: estimatedInput + maximumOutput + BudgetArithmetic.Margin)).ConfigureAwait(false);
            throw Stalled(goal);
        }
    }

    /// <summary>
    /// The reservation of a model request of <paramref name="turn"/> that reserves <paramref name="estimatedInput"/>,
    /// <paramref name="maximumOutput"/> and the margin, in the class it fits; null without a goal at work (B2, B3).
    /// </summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.GoalBudgetExhausted"/>: it fits no class (R5).</exception>
    public static BudgetReserved? Request(SessionRecord record, KernelPorts ports, TurnId turn, long estimatedInput, long maximumOutput)
    {
        if (record.ActiveGoal is not { } goal || !BudgetLedger.AtWork(goal.Phase))
        {
            return null;
        }

        long tokens = estimatedInput + maximumOutput + BudgetArithmetic.Margin;
        BudgetClass budgetClass = goal.Ledger.ClassFor(tokens, tools: 0, requests: 1, Elapsed(goal, ports.Time))
            ?? throw new Ag1Exception(ErrorCodes.GoalBudgetExhausted, Unaffordable(goal, tokens));
        return new BudgetReserved(ReservationId.New(ports.Ids), goal.Id, budgetClass, BudgetKind.ModelRequest, tokens, TurnId: turn, EstimatedInput: estimatedInput, MaximumOutput: maximumOutput, Margin: BudgetArithmetic.Margin);
    }

    /// <summary>
    /// One line of the tail's <c>&lt;goal&gt;</c>: the spend of each limited dimension against its limit (B8). An unlimited dimension names
    /// no usage figure at all. A live Qwen 4 run read the leading count in <c>3/no limit</c> as a three-call cap despite the suffix, and
    /// began conserving calls. The ledger and owner-facing meters retain the actual spend; the model needs an unambiguous constraint cue.
    /// </summary>
    public static string SpendLine(GoalRecord goal, long elapsedMs)
    {
        (long tokens, long tools, long requests) = goal.Ledger.Spent(normalOnly: false);
        GoalBudgets limits = goal.Ledger.Limits;
        if (!limits.LimitsTokens && !limits.LimitsRequests && !limits.LimitsToolCalls && !limits.LimitsTime)
        {
            return "budget: unrestricted";
        }

        return "budget: tokens " + Of(tokens, limits.LimitsTokens, limits.Tokens) + ", model requests " + Of(requests, limits.LimitsRequests, limits.ModelRequests)
            + ", tool calls " + Of(tools, limits.LimitsToolCalls, limits.ToolCalls) + ", time "
            + (limits.LimitsTime ? FormattableString.Invariant($"{elapsedMs / 1_000}s/{limits.WallClockMs / 1_000}s") : "unrestricted");
    }

    /// <summary>Why this goal stopped, including a pause when the next turn could not be admitted.</summary>
    public static string Why(GoalRecord goal) =>
        goal.ContinuationRefused ? "the next automatic turn could not start" : Explain(goal.StallReason);

    public static string Explain(StallReason? reason) => reason switch
    {
        StallReason.NoProgress => "three turns in a row made no progress",
        StallReason.Repetition => "the same call was blocked twice as a repetition",
        StallReason.BudgetExhausted => "it reached a limit of its budget",
        StallReason.UsageUnresolved => "more than three model requests never reported what they used",
        null => "the user paused it",
        _ => "for a reason the journal holds",
    };

    private static string Of(long spent, bool limited, long limit) =>
        limited ? FormattableString.Invariant($"{spent}/{limit}") : "unrestricted";

    private static string Unaffordable(GoalRecord goal, long tokens)
    {
        (long spent, long tools, long requests) = goal.Ledger.Spent(normalOnly: false);
        GoalBudgets limits = goal.Ledger.Limits;
        return FormattableString.Invariant(
            $"Goal {TypedId.Format(goal.Id)} cannot pay for its next model request: it needs {tokens} tokens and one request, and {limits.Tokens - spent} tokens and {limits.ModelRequests - requests} requests remain ({tools} tool calls used). Nothing was sent; the goal waits for the user to raise or remove its limits.");
    }
}
