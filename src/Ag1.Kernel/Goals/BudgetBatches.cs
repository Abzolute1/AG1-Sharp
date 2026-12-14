using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// What the ledger adds to a batch of the session's stream before it is appended (plan revision 47,
/// design notes B2, B4, B7, R3), so that no path which starts or ends an operation, or
/// answers or abandons a model request, can leave its budget out:
/// <list type="bullet">
/// <item>after the <c>op.started</c> of an operation of the goal at work, its reservation;</item>
/// <item>after an operation's outcome, the settlement of its reservation with 0 tokens;</item>
/// <item>after <c>turn.model_responded</c>, the settlement of the request's reservation with the reported usage;</item>
/// <item>before the <c>turn.ended</c> of a turn whose request was never answered, that reservation unresolved;</item>
/// <item>after a settlement, the stall it owes, unless the batch stalls the goal anyway.</item>
/// </list>
/// The journal checks every one of them (D10); this only keeps the Kernel from forgetting one.
/// </summary>
internal static class BudgetBatches
{

    /// <summary>
    /// A close the Kernel appends itself, a summary request's settlement or its unresolved request (plan revision 48,
    /// R2), with the stall it owes the journal, if any.
    /// </summary>
    public static EventPayload[] Closing(SessionRecord record, EventPayload closing)
    {
        if (record.ActiveGoal is not { } goal)
        {
            return [closing];
        }

        BudgetLedger ledger = goal.Ledger.Copy();
        ledger.Apply(closing);
        if (!BudgetLedger.CanStall(goal.Phase))
        {
            return [closing];
        }

        StallReason? owed = ledger.Unresolved > BudgetArithmetic.MaxUnresolved ? StallReason.UsageUnresolved : ledger.Exhausted ? StallReason.BudgetExhausted : null;
        return owed is { } reason ? [closing, new GoalStalled(goal.Id, reason)] : [closing];
    }

    /// <summary>The batch <paramref name="batch"/> with what its budget needs, for the session as <paramref name="record"/> stands.</summary>
    public static EventPayload[] Augment(SessionRecord record, EventPayload[] batch, IIdSource ids)
    {
        if (record.ActiveGoal is not { } goal)
        {
            return batch;
        }

        BudgetLedger ledger = goal.Ledger.Copy();
        GoalPhase phase = goal.Phase;
        bool stalls = batch.Any(payload => payload is GoalStalled stalled && stalled.GoalId == goal.Id);
        var proposed = new Dictionary<OperationId, string>();
        var output = new List<EventPayload>(batch.Length + 4);

        void Add(EventPayload payload)
        {
            output.Add(payload);
            ledger.Apply(payload);
            phase = GoalRecord.After(phase, goal.Id, payload);
        }

        void Close(EventPayload closing)
        {
            Add(closing);

            // The journal owes a stall from an executing or verifying goal after a close (D10); the batch's own answers it.
            if (stalls || !BudgetLedger.CanStall(phase))
            {
                return;
            }

            StallReason? owed = ledger.Unresolved > BudgetArithmetic.MaxUnresolved ? StallReason.UsageUnresolved : ledger.Exhausted ? StallReason.BudgetExhausted : null;
            if (owed is { } reason)
            {
                stalls = true;
                Add(new GoalStalled(goal.Id, reason));
            }
        }

        foreach (EventPayload payload in batch)
        {
            if (payload is TurnEnded ended && ledger.HeldFor(ended.TurnId) is { } unanswered)
            {
                Close(new BudgetUnresolved(unanswered));
            }

            Add(payload);
            switch (payload)
            {
                case OpProposed fresh:
                    proposed[fresh.OperationId] = fresh.Kind;
                    break;
                case OpStarted started when BudgetLedger.AtWork(phase) && KindOf(record, goal, proposed, started.OperationId) is { } kind
                    && IsModelCall(kind):
                    Add(new BudgetReserved(ReservationId.New(ids), goal.Id, BudgetLedger.ClassOf(kind), BudgetKind.ToolCall, Tokens: 0, OperationId: started.OperationId));
                    break;
                case TurnModelResponded responded when ledger.HeldFor(responded.TurnId) is { } request:
                    Close(new BudgetSettled(request, BudgetArithmetic.Charge(responded.InputTokens, responded.OutputTokens, responded.CachedInputTokens ?? 0)));
                    break;
                case OpSucceeded or OpFailed or OpCancelled or OpInterrupted when ledger.HeldFor(OperationOf(payload)) is { } call:
                    Close(new BudgetSettled(call, 0));
                    break;
            }
        }

        return output.Count == batch.Length ? batch : [.. output];
    }

    /// <summary>
    /// Whether an operation of <paramref name="kind"/> is a model's tool call, named by its tool; the harness's own
    /// (<c>write.preview</c>, <c>context.freshness</c> and the like) serve a call or a request and reserve nothing (R6, R7).
    /// </summary>
    public static bool IsModelCall(string kind) => !kind.Contains('.', StringComparison.Ordinal);

    /// <summary>The kind of an operation of the goal, proposed before or in this batch; null for one that is not the goal's.</summary>
    private static string? KindOf(SessionRecord record, GoalRecord goal, Dictionary<OperationId, string> proposed, OperationId operation) =>
        proposed.TryGetValue(operation, out string? kind) ? kind
        : goal.Operations.Contains(operation) ? record.Operation(operation).Kind
        : null;

    private static OperationId OperationOf(EventPayload outcome) => outcome switch
    {
        OpSucceeded succeeded => succeeded.OperationId,
        OpFailed failed => failed.OperationId,
        OpCancelled cancelled => cancelled.OperationId,
        _ => ((OpInterrupted)outcome).OperationId,
    };
}
