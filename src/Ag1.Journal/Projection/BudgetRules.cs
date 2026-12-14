using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules of a goal's budget ledger (design spec P4.4 contract 11, fixed rule F-6; plan revision 35,
/// design notes D10). Every model request and tool call is reserved before it is dispatched,
/// and no reservation takes a dimension over its limit; ordinary work never takes one into the 15 % verification
/// reserve. A settled request is charged what the provider reported under <see cref="BudgetArithmetic.Charge"/> (audit
/// of 2026-12-02, G4: cache reads at a tenth), never cut down further; every other reservation is charged in full, and
/// nothing is refunded on uncertainty. A settlement stores its charge, so goals settled before G4, in full, replay as
/// they were charged. A goal that executes or verifies and reaches a limit, or
/// carries more than three unresolved reservations, stalls in the same batch. <c>budget.reviewed</c> needs the
/// <c>budget.resolve</c> host-control subject and is refused until part 2f builds it.
/// </summary>
internal static class BudgetRules
{
    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case BudgetReserved reserved:
                Reserve(reserved, session, context, tables);
                break;
            case BudgetSettled settled:
                Close(settled.ReservationId, settled.Tokens, session, context, tables);
                break;
            case BudgetUnresolved unresolved:
                Close(unresolved.ReservationId, settledTokens: null, session, context, tables);
                break;
        }
    }

    /// <summary>Whether the goal's charged spend has reached a limit of tokens, tool calls or model requests.</summary>
    public static bool Exhausted(GoalRow goal, JournalTables tables)
    {
        (long tokens, long tools, long requests) = tables.Budget.Spent(goal.GoalId, normalOnly: false);
        return tokens >= goal.Budgets.Tokens || tools >= goal.Budgets.ToolCalls || requests >= goal.Budgets.ModelRequests;
    }

    /// <summary>
    /// Whether what is left of the goal's token limit cannot pay for a model request that reserves <paramref name="needed"/> tokens (schema
    /// 13, row D-P8-115): its limit was reached for that request, so it pauses there. False without a positive need.
    /// </summary>
    public static bool Short(GoalRow goal, long? needed, JournalTables tables) =>
        needed is > 0 and long tokens && tables.Budget.Spent(goal.GoalId, normalOnly: false).Tokens > goal.Budgets.Tokens - tokens;

    /// <summary>Whether the goal's wall clock has reached its limit at the event of <paramref name="context"/>.</summary>
    public static bool OutOfTime(GoalRow goal, in EventContext context, JournalTables tables) => ElapsedMs(goal, context, tables) >= goal.Budgets.WallClockMs;

    /// <summary>
    /// The milliseconds of the goal's wall-clock budget spent at the event of <paramref name="context"/> (plan departure of
    /// 2026-12-03): counted as <see cref="GoalClock"/> counts them, only while the Host ran and the session was at work, from the
    /// events of the session's stream since <c>goal.started</c>; the Kernel counts the same from the same events.
    /// </summary>
    public static long ElapsedMs(GoalRow goal, in EventContext context, JournalTables tables) =>
        (tables.Streams.GoalClock(StreamId.ForSession(goal.SessionId), goal.StartedSeq.Value, context.Seq.Value)
            ?? throw Reject.NotFound($"The start of goal {goal.GoalId}"))
        .ElapsedMs(context.OccurredUtc, context.Epoch.Value);

    private static void Reserve(BudgetReserved reserved, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "A reservation cannot be made while");
        if (tables.Budget.Find(reserved.ReservationId) is not null)
        {
            throw Reject.AlreadyExists($"Reservation {reserved.ReservationId}");
        }

        GoalRow goal = GoalRules.Load(reserved.GoalId, session, tables);
        if (goal.Phase is not (GoalPhase.Planning or GoalPhase.PlanSubmitted or GoalPhase.Executing or GoalPhase.Verifying or GoalPhase.Committing))
        {
            throw Reject.Precondition($"Goal {goal.GoalId} is {goal.Phase}; only a goal at work reserves its budget.");
        }

        RequireShape(reserved, session, goal, tables);
        RequireWithinLimits(reserved, goal, context, tables);
        tables.Budget.Write(new BudgetEntryRow(
            reserved.ReservationId, goal.GoalId, reserved.Class, reserved.Kind, reserved.OperationId, reserved.TurnId, reserved.Tokens,
            BudgetState.Held, SettledTokens: null, context.Seq, ClosedSeq: null));
    }

    /// <summary>A model request names its open turn and carries its three parts; a tool call names its operation of the goal.</summary>
    private static void RequireShape(BudgetReserved reserved, SessionRow session, GoalRow goal, JournalTables tables)
    {
        if (reserved.Class == BudgetClass.None || reserved.Tokens < 0)
        {
            throw Reject.InvalidPayload("A reservation has a class and no negative tokens.");
        }

        switch (reserved.Kind)
        {
            case BudgetKind.ModelRequest:
                if (reserved.TurnId is not { } turn || reserved.OperationId is not null
                    || reserved.EstimatedInput is not { } input || reserved.MaximumOutput is not { } output || reserved.Margin != BudgetArithmetic.Margin
                    || input < 0 || output < 0 || reserved.Tokens != input + output + BudgetArithmetic.Margin)
                {
                    throw Reject.InvalidPayload($"A model request's reservation names its turn, and reserves its estimated input, its maximum output and a margin of {BudgetArithmetic.Margin}, their sum.");
                }

                TurnRules.LoadOpenTurn(turn, session, tables);
                break;
            case BudgetKind.ToolCall:
                if (reserved.OperationId is not { } operation || reserved.TurnId is not null
                    || reserved.EstimatedInput is not null || reserved.MaximumOutput is not null || reserved.Margin is not null)
                {
                    throw Reject.InvalidPayload("A tool call's reservation names its operation and nothing of a model request.");
                }

                OperationRules.Load(operation, session, tables);
                if (tables.Goals.GoalOf(operation) != goal.GoalId)
                {
                    throw Reject.Precondition($"Operation {operation} does not run under goal {goal.GoalId}.");
                }

                break;
            default:
                throw Reject.InvalidPayload("A reservation is for a model request or a tool call.");
        }
    }

    /// <summary>After the reservation no dimension is over its limit, and ordinary work's spend is not into the reserve (F-6).</summary>
    private static void RequireWithinLimits(BudgetReserved reserved, GoalRow goal, in EventContext context, JournalTables tables)
    {
        GoalBudgets limits = goal.Budgets;
        long tools = reserved.Kind == BudgetKind.ToolCall ? 1 : 0;
        long requests = reserved.Kind == BudgetKind.ModelRequest ? 1 : 0;
        long elapsed = ElapsedMs(goal, context, tables);

        (long allTokens, long allTools, long allRequests) = tables.Budget.Spent(goal.GoalId, normalOnly: false);
        if (allTokens + reserved.Tokens > limits.Tokens || allTools + tools > limits.ToolCalls || allRequests + requests > limits.ModelRequests
            || elapsed > limits.WallClockMs)
        {
            throw Reject.Precondition($"Reservation {reserved.ReservationId} would take goal {goal.GoalId} over a limit of its budget {limits}.");
        }

        if (reserved.Class != BudgetClass.Normal)
        {
            return;
        }

        (long normalTokens, long normalTools, long normalRequests) = tables.Budget.Spent(goal.GoalId, normalOnly: true);
        if (normalTokens + reserved.Tokens > BudgetArithmetic.NormalCeiling(limits.Tokens)
            || normalTools + tools > BudgetArithmetic.NormalCeiling(limits.ToolCalls)
            || normalRequests + requests > BudgetArithmetic.NormalCeiling(limits.ModelRequests)
            || elapsed > BudgetArithmetic.NormalCeiling(limits.WallClockMs))
        {
            throw Reject.Precondition($"Reservation {reserved.ReservationId} is ordinary work, and would take goal {goal.GoalId} into its verification reserve of {BudgetArithmetic.ReservePercent} % (F-6).");
        }
    }

    /// <summary>Settles a reservation with the reported usage, or leaves it unresolved; either way it stays charged.</summary>
    private static void Close(ReservationId reservationId, long? settledTokens, SessionRow session, in EventContext context, JournalTables tables)
    {
        BudgetEntryRow entry = tables.Budget.Find(reservationId) ?? throw Reject.NotFound($"Reservation {reservationId}");
        GoalRow goal = GoalRules.Load(entry.GoalId, session, tables);
        if (entry.State != BudgetState.Held)
        {
            throw Reject.Precondition($"Reservation {reservationId} is {entry.State}; a reservation is settled or left unresolved once.");
        }

        if (settledTokens < 0)
        {
            throw Reject.InvalidPayload("A settled request reports no negative usage.");
        }

        tables.Budget.Write(entry with
        {
            State = settledTokens is null ? BudgetState.Unresolved : BudgetState.Settled,
            SettledTokens = settledTokens,
            ClosedSeq = context.Seq,
        });

        if (goal.Phase is not (GoalPhase.Executing or GoalPhase.Verifying))
        {
            return;
        }

        if (tables.Budget.CountUnresolved(goal.GoalId) > BudgetArithmetic.MaxUnresolved)
        {
            context.Batch.StallOwed(goal.GoalId, StallReason.UsageUnresolved);
        }
        else if (Exhausted(goal, tables))
        {
            context.Batch.StallOwed(goal.GoalId, StallReason.BudgetExhausted);
        }
    }
}
