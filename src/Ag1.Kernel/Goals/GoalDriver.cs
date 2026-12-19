using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Goals;

/// <summary>
/// Carries a goal from one turn to the next without the owner (plan revision 171, row D-P8-93). A turn that ends while the session's
/// goal executes or verifies, or drafts its plan (2026-12-10), because the model ended its answer without <c>complete</c> or because the turn made as many requests as
/// one turn may, is followed at once by a turn whose prompt is the harness's: what is still open and what is left of the budget. It
/// stops when the goal completes, waits for a review or a plan's answer, stalls (its guards count these turns as any other) or is
/// cancelled; when its budget is spent, which stalls it; when a turn fails, is stopped or is refused an approval nobody was there to
/// give; when the session is not active; and after <see cref="MostIdleTurns"/> turns in a row in which the model did nothing but
/// answer. It decides nothing of the goal: it only starts turns, each admitted as the owner's would be.
/// </summary>
internal static class GoalDriver
{
    /// <summary>How many turns in a row that only answered, and ran no tool call, end the continuation: the model has nothing more to do unasked.</summary>
    public const int MostIdleTurns = 3;

    /// <summary>The words every continuation begins with, so that the model and the owner see whose words they are.</summary>
    public const string Marker = "[From the harness, not the owner]";

    private const int MostCriterionChars = 160;

    /// <summary>
    /// The end of <paramref name="first"/>, then of each turn that follows it while the goal goes on: <paramref name="next"/> runs a turn
    /// for a prompt, <paramref name="on"/> says whether continuing is on and the owner has not asked to cancel the goal since.
    /// </summary>
    public static Task<TurnResult> FollowAsync(Task<TurnResult> first, Func<SessionRecord> record, Func<bool> on, Func<string, Task<TurnResult>> next, TimeProvider time, CancellationToken stop) =>
        FollowAsync(first, record, on, next, owner: null, time, stop);

    /// <summary>
    /// As <see cref="FollowAsync(Task{TurnResult}, Func{SessionRecord}, Func{bool}, Func{string, Task{TurnResult}}, TimeProvider, CancellationToken)"/>,
    /// with the owner's messages (2026-12-11, <c>goal.say</c>): before each turn the driver would start, <paramref name="owner"/> starts the turn
    /// of the owner's next message when one waits, and the harness's continuation follows it. An owner's turn neither counts as a turn that only
    /// answered nor ends a run of them: the idle count is what it was before it. With <paramref name="ownerFirst"/>, <paramref name="first"/> is
    /// such a turn.
    /// </summary>
    public static async Task<TurnResult> FollowAsync(Task<TurnResult> first, Func<SessionRecord> record, Func<bool> on, Func<string, Task<TurnResult>> next, Func<Func<Task<TurnResult>>?>? owner, TimeProvider time, CancellationToken stop, bool ownerFirst = false, Func<GoalPaused, Task>? pause = null)
    {
        TurnResult ended = await first.ConfigureAwait(false);
        int idle = !ownerFirst && Idle(ended) ? 1 : 0;
        while (on() && !stop.IsCancellationRequested && Continues(record(), ended, idle) && record().ActiveGoal is { } goal)
        {
            bool owners = false;
            try
            {
                Task<TurnResult>? said = owner?.Invoke()?.Invoke();
                owners = said is not null;
                ended = await (said ?? next(goal.Phase == GoalPhase.Planning ? Planning(goal) : Prompt(goal, BudgetGate.Elapsed(goal, time), record().Shelf, idle, record().Cognition))).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested || !on())
            {
                break;
            }
            catch (Ag1Exception)
            {
                // Never return an earlier successful turn as the outcome of a refused continuation.
                // A concurrent cancel or a goal already stalled owns its own outcome.
                if (!owners && on() && !stop.IsCancellationRequested && pause is not null
                    && record() is { State: SessionState.Active, OpenTurn: null, ActiveGoal: { } active }
                    && active.Id == goal.Id && BudgetLedger.CanStall(active.Phase))
                {
                    await pause(new GoalPaused(active.Id) { ContinuationRefused = true }).ConfigureAwait(false);
                }

                throw;
            }

            idle = owners ? idle : Idle(ended) ? idle + 1 : 0;
        }

        return ended;
    }

    /// <summary>The <c>goal.abandoned</c> of the session's goal for <paramref name="reason"/>, or "cancelled by the user" (G2).</summary>
    /// <exception cref="Ag1Exception">There is no goal that has not ended, or it waits for the user's review.</exception>
    public static GoalAbandoned Abandoning(SessionRecord record, string? reason)
    {
        ArgumentNullException.ThrowIfNull(record);
        GoalRecord goal = record.ActiveGoal ?? throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Session {record.SessionId} has no goal to cancel.");
        if (goal.Phase == GoalPhase.ReviewRequired)
        {
            throw new Ag1Exception(ErrorCodes.GoalPhaseInvalid, $"Goal {goal.Id} waits for your review; accept it or return it to the work.");
        }

        string why = string.IsNullOrWhiteSpace(reason) ? "cancelled by the user" : reason.Trim();
        return why.Length <= GoalSpec.MaxReason
            ? new GoalAbandoned(goal.Id, why)
            : throw new MalformedValueException(ErrorCodes.TextMalformed, $"A reason is at most {GoalSpec.MaxReason} characters.");
    }

    /// <summary>Whether the turn that ended as <paramref name="ended"/> is followed by the next, <paramref name="idle"/> idle turns in a row so far.</summary>
    public static bool Continues(SessionRecord record, TurnResult ended, int idle)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(ended);
        return record.State == SessionState.Active
            && Carries(record.ActiveGoal)
            && !Unanswered(record.ActiveGoal)
            && ended.Outcome is TurnOutcome.EndTurn or TurnOutcome.RequestLimit
            && !ended.BlockedOnApproval
            && idle < MostIdleTurns;
    }

    /// <summary>
    /// Whether <paramref name="goal"/> is one whose work goes on from turn to turn: executing or verifying. A turn of such a goal is cut
    /// at <see cref="KernelOptions.GoalRequestsPerTurn"/>; any other turn has no cap of its own (row D-P8-122).
    /// </summary>
    public static bool Carries(Sessions.GoalRecord? goal) => goal is { Phase: GoalPhase.Planning or GoalPhase.Executing or GoalPhase.Verifying };

    /// <summary>
    /// Whether <paramref name="goal"/> plans again after a plan nobody accepted and the owner said nothing of (2026-12-10): it expired, could
    /// not be put to anyone, or was turned down without a word. Its work waits for the owner rather than putting plan after plan to nobody.
    /// </summary>
    public static bool Unanswered(Sessions.GoalRecord? goal) =>
        goal is { Phase: GoalPhase.Planning, Plan.Rejection: { } rejection } && !rejection.StartsWith(PlanSubmission.OwnerSaid, StringComparison.Ordinal);

    /// <summary>Whether a turn only answered: it ended at its first request, so ran no tool call.</summary>
    public static bool Idle(TurnResult ended)
    {
        ArgumentNullException.ThrowIfNull(ended);
        return ended.Outcome == TurnOutcome.EndTurn && ended.Requests <= 1;
    }

    /// <summary>
    /// The continuation's prompt: whose words they are, the criteria still to meet, each pinned check that has no current pass, and
    /// what is left of each budget. The goal's statement stays in the tail of every request; one longer than the tail shows is named by
    /// its artifact here as there, from <paramref name="shelf"/> (row D-P8-119). A goal that works an accepted plan is told its step now
    /// and the next ones, from the to-do list of <paramref name="cognition"/> (2026-12-10).
    /// </summary>
    public static string Prompt(GoalRecord goal, long elapsedMs, ArtifactShelf? shelf = null, int consecutiveIdleTurns = 0, CognitionRecord? cognition = null)
    {
        ArgumentNullException.ThrowIfNull(goal);
        var text = new StringBuilder(Marker).Append(" The goal is not complete yet, so the harness starts this turn to continue it.");
        GoalStarted started = goal.Started;
        if (GoalText.Find(shelf, goal.Id) is { } whole)
        {
            string id = Domain.Ids.TypedId.Format(whole.ArtifactId);
            text.Append("\nThe goal's whole text is artifact ").Append(id).Append("; read it with artifact op read, id ").Append(id).Append(", whenever you need more than the <goal> section shows.");
        }

        if (started.Criteria.Count > 0)
        {
            text.Append("\nCriteria to meet:");
            foreach (string criterion in started.Criteria)
            {
                string line = criterion.ReplaceLineEndings(" ").Trim();
                text.Append("\n- ").Append(line.Length <= MostCriterionChars ? line : line[..MostCriterionChars] + "...");
            }
        }

        GoalRequirement[] requirements = [.. started.Requirements ?? []];
        if (requirements.Length > 0)
        {
            text.Append("\nNon-negotiable requirements (a model claim is not proof):");
            foreach (GoalRequirement requirement in requirements)
            {
                text.Append("\n- [").Append(requirement.Id).Append("] ").Append(requirement.Text).Append("\n  Cite the latest ").Append(requirement.VerifierId).Append(" receipt. It must pass after your last change.");
            }
        }

        string[] open = [.. started.Verifiers.Select(verifier => Open(goal, verifier.VerifierId)).OfType<string>()];
        if (open.Length > 0)
        {
            text.Append("\nChecks without a current pass: ").Append(string.Join(", ", open)).Append('.');
        }

        // A receipt that failed on the current workspace is evidence, not an invitation to burn
        // more turns re-running the identical verifier.  The previous wording named every
        // non-passing verifier but gave a long-reasoning model no distinction between "not run"
        // and "already failed without a subsequent change", which repeatedly produced check /
        // complete loops in supervised coding runs.
        string[] unchangedFailures = [.. started.Verifiers
            .Select(verifier => (Verifier: verifier.VerifierId, Receipt: goal.LatestReceipt(verifier.VerifierId)))
            .Where(entry => entry.Receipt is { Status: VerificationStatus.Failed } && !goal.ChangedSince(entry.Receipt))
            .Select(static entry => entry.Verifier)];
        if (unchangedFailures.Length > 0)
        {
            text.Append("\nCurrent verifier failure with no subsequent workspace change: ")
                .Append(string.Join(", ", unchangedFailures))
                .Append(". Do not rerun an unchanged failed verifier or call complete with its failed receipt. First make one concrete evidence-backed repair, or state one specific external blocker; then run the affected verifier once.");
        }

        // What is left of each budget that has a limit; a budget without one is not named (row D-P8-115).
        (long tokens, long tools, long requests) = goal.Ledger.Spent(normalOnly: false);
        GoalBudgets limits = goal.Ledger.Limits;
        string[] left =
        [
            .. limits.LimitsRequests ? [string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, limits.ModelRequests - requests)} model requests")] : Array.Empty<string>(),
            .. limits.LimitsTokens ? [string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, limits.Tokens - tokens)} tokens")] : Array.Empty<string>(),
            .. limits.LimitsToolCalls ? [string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, limits.ToolCalls - tools)} tool calls")] : Array.Empty<string>(),
            .. limits.LimitsTime ? [string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, limits.WallClockMs - elapsedMs) / 60_000} minutes")] : Array.Empty<string>(),
        ];
        if (left.Length > 0)
        {
            text.Append("\nBudget left: ").Append(string.Join(", ", left)).Append('.');
        }

        text.Append(cognition is not null && PlanProgress.Of(goal, cognition) is { } plan ? Steps(plan) : string.Empty);
        if (consecutiveIdleTurns > 0)
        {
            text.Append("\nThe preceding goal turn ended without a tool call. Do not restate a plan: take one concrete tool action now, or state one specific blocker that requires the owner. If you need to reason, keep it to selecting that next action.");
        }

        text.Append(started.Verifiers.Count == 0
            ? "\nGo on with the work. This goal has no verifier: when every criterion is met, call complete once with a summary and evidence: [] for the owner's review; do not cite file hashes, operation ids, reads, or other evidence. If something blocks you, say what."
            : "\nGo on with the work. When every criterion is met, check each verifier after your last change and call complete; if something blocks you, say what.");
        text.Append(" Once the required artifacts and required checks are satisfied, complete immediately. Do not spend another goal turn deleting temporary output, renaming files, or doing cosmetic cleanup unless a named criterion requires it; mention harmless leftovers in the completion summary instead.");
        return text.ToString();
    }

    /// <summary>The continuation of a goal whose plan is being drafted: go on reading and drafting, then submit; nothing else is open yet.</summary>
    public static string Planning(GoalRecord goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        int steps = goal.Plan.Draft.Steps.Count;
        return Marker + " The goal's plan is not submitted yet, so the harness starts this turn to continue drafting it. "
            + string.Create(CultureInfo.InvariantCulture, $"The draft has {steps} steps. ")
            + "Go on as the <plan> section says: read what is still to read, add the steps with submit_plan, then send op submit with a title. Nothing changes the workspace until the user accepts the plan.";
    }

    /// <summary>The continuation's line of an accepted plan: how far it has come, the step now in whole, and the ids of the next ones.</summary>
    public static string Steps(PlanProgress plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return "\nThe plan: " + plan.Count() + (plan.Current is { } now
            ? ". The step now is " + plan.Now(now) + (plan.Next.Count > 0 ? "; then " + string.Join(", then ", plan.Next.Select(static step => step.Id)) : string.Empty) + "."
            : "; every step is done.");
    }

    /// <summary>A pinned check with no passed receipt that stands for the files, with why; null when it has one.</summary>
    private static string? Open(GoalRecord goal, string verifierId) => goal.LatestReceipt(verifierId) switch
    {
        null => verifierId + " (not run)",
        { Status: VerificationStatus.Passed } receipt when !goal.ChangedSince(receipt) => null,
        { Status: VerificationStatus.Passed } => verifierId + " (passed before the latest change)",
        { Status: VerificationStatus.Failed } => verifierId + " (failed)",
        { Status: VerificationStatus.NoTests } => verifierId + " (found no tests)",
        { Status: VerificationStatus.TimedOut } => verifierId + " (timed out)",
        _ => verifierId + " (inconclusive)",
    };
}
