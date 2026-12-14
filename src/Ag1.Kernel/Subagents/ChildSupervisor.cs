using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// The tap on a child's session journal (plan revision 52, T5 to T8). It sees each of the child's batches before it is
/// appended and after it, and keeps the parent's stream in step:
/// <list type="bullet">
/// <item><description>
/// before a model request: the turn limit and the token limit when the child has them (row D-P8-124), the parent's checkpoint, and
/// under a goal the request's reservation on the parent's goal;
/// </description></item>
/// <item><description>after its response: the settlement;</description></item>
/// <item><description>after a call's outcome: the checkpoint, and the count of identical proposals.</description></item>
/// </list>
/// A reservation the journal or the goal refuses fails the request before it is appended, so it is never sent.
/// </summary>
internal sealed class ChildSupervisor : IJournalTap
{
    private const int Repetitions = 3;
    private const int MostReferences = 20;

    private readonly ExecutionScope _parent;
    private readonly SessionJournal _child;
    private readonly SubagentId _id;
    private readonly int _run;
    private readonly SubagentLimits _limits;
    private readonly long _maxOutput;
    private readonly List<string> _calls = [];
    private readonly List<string> _receipts = [];
    private ReservationId? _held;
    private bool _checkpointed;
    private readonly int _turnsBefore;
    private int _turn;
    private long _tokens;

    // turnsBefore: the turns of the child's earlier runs; a resumed run's turns continue them, and its limit counts them (R5).
    public ChildSupervisor(ExecutionScope parent, SessionJournal child, SubagentId id, int run, SubagentLimits limits, long maxOutput, int turnsBefore = 0)
    {
        _turnsBefore = turnsBefore;
        _parent = parent;
        _child = child;
        _id = id;
        _run = run;
        _limits = limits;
        _maxOutput = maxOutput;
    }

    /// <summary>Cancelled to stop the child; set by the run that drives it.</summary>
    public CancellationTokenSource? Stop { get; set; }

    /// <summary>
    /// A tool whose calls are not counted as repetitions: a reviewer's <c>verdict</c> (2026-12-10), which may be sent again unchanged to
    /// insist on it, and which is bounded by its own three calls.
    /// </summary>
    public string? Repeatable { get; init; }

    /// <summary>Why the supervisor stopped the child; null while it has not.</summary>
    public string? Failure { get; private set; }

    public async ValueTask BeforeAsync(IReadOnlyList<EventPayload> batch)
    {
        if (batch.OfType<TurnModelRequested>().FirstOrDefault() is not { } requested)
        {
            return;
        }

        _turn = _turnsBefore + requested.Request;
        ContextCompiled? compiled = batch.OfType<ContextCompiled>().FirstOrDefault();
        long estimated = compiled?.Compile is { } report ? report.TokensAfter + report.FixedTokens : 0;

        // What the request can spend is the output limit it is sent with (row D-P8-95), never more than the session's.
        long maxOutput = Math.Min(_maxOutput, compiled?.Parts?.MaxOutputTokens ?? _maxOutput);
        // A child spawned since row D-P8-124 has a turn limit only when its parent gave one, and no token limit; an older child keeps its own.
        if ((_limits.LimitsTurns && _turn > _limits.Turns) || (_limits.LimitsTokens && _tokens + estimated + maxOutput > _limits.Tokens))
        {
            throw Fail(ErrorCodes.SubagentLimit, _turn > _limits.Turns ? FormattableString.Invariant($"it reached its limit of {_limits.Turns} turns") : FormattableString.Invariant($"its next request would take it over its {_limits.Tokens} tokens"));
        }

        // A goal that stalled, its budget spent by this child's last answer or otherwise, pays for no more of its requests (2026-12-10).
        if (_parent.Record.ActiveGoal is { Phase: GoalPhase.Stalled } stalled)
        {
            throw Fail(
                ErrorCodes.GoalBudgetExhausted,
                stalled.StallReason == StallReason.BudgetExhausted ? "the goal's budget cannot pay for its next request" : "the goal stalled (" + (stalled.StallReason?.ToString() ?? "paused") + ")");
        }

        await CheckpointAsync(FormattableString.Invariant($"turn {_turn}: asking the model")).ConfigureAwait(false);
        BudgetReserved? reserved;
        try
        {
            reserved = Goals.BudgetGate.Request(_parent.Record, _parent.Ports, _parent.TurnId, estimated, maxOutput);
            if (reserved is not null)
            {
                await _parent.Journal.AppendAsync(reserved).ConfigureAwait(false);
            }
        }
        catch (Ag1Exception refused) when (refused.Code == ErrorCodes.GoalBudgetExhausted || refused.Code == ErrorCodes.PreconditionViolated)
        {
            throw Fail(ErrorCodes.GoalBudgetExhausted, "the goal's budget cannot pay for its next request");
        }

        _held = reserved?.ReservationId;
    }

    public async ValueTask AfterAsync(IReadOnlyList<EventPayload> batch)
    {
        foreach (EventPayload payload in batch)
        {
            switch (payload)
            {
                case TurnModelResponded responded:
                    // The parent's goal is charged by the one rule of the budget (audit G4), and so is the child's own limit.
                    long charged = Domain.Policy.BudgetArithmetic.Charge(responded.InputTokens, responded.OutputTokens, responded.CachedInputTokens ?? 0);
                    _tokens += charged;
                    await CountAsync(batch.OfType<ContextRecorded>()).ConfigureAwait(false);
                    if (_held is { } held)
                    {
                        _held = null;
                        // With the stall it owes the journal when it spends the goal's last (2026-12-10).
                        await _parent.Journal.AppendAsync(Goals.BudgetBatches.Closing(_parent.Record, new BudgetSettled(held, charged))).ConfigureAwait(false);
                    }

                    break;
                case OpSucceeded or OpFailed when _child.Record.Operation(OperationOf(payload)) is { } operation && Goals.BudgetBatches.IsModelCall(operation.Kind):
                    _receipts.Add("receipt:" + TypedId.Format(operation.Id));
                    await CheckpointAsync(FormattableString.Invariant($"turn {_turn}: {operation.Kind} {(payload is OpSucceeded ? "succeeded" : "failed")}")).ConfigureAwait(false);
                    break;
            }
        }
    }

    /// <summary>
    /// Counts the calls of an answer as it was recorded, worded once (CV-8): the tool and its canonical arguments (T8).
    /// Three in a row that are the same stop the child before the third runs.
    /// </summary>
    private async Task CountAsync(IEnumerable<ContextRecorded> recorded)
    {
        foreach (RecordedMessage message in recorded.SelectMany(static entry => entry.Messages))
        {
            byte[] stored = await ReceiptStore.ReadAsync(_parent.Ports.Blobs, message.Digest, CancellationToken.None).ConfigureAwait(false);
            if (Contracts.Model.ModelCodec.DecodeMessage(stored) is Contracts.Model.AssistantMessage answer)
            {
                _calls.AddRange(answer.Blocks.OfType<Contracts.Model.ToolCallBlock>()
                    .Where(call => !string.Equals(call.Name, Repeatable, StringComparison.Ordinal))
                    .Select(static call => call.Name + "\0" + Canonical(call.ArgumentsText)));
            }
        }

        if (_calls.Count >= Repetitions && _calls.TakeLast(Repetitions).Distinct(StringComparer.Ordinal).Count() == 1)
        {
            Failure ??= "repetition: three identical calls in a row";
            await (Stop?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);
        }
    }

    private static string Canonical(string arguments)
    {
        try
        {
            return System.Text.Encoding.UTF8.GetString(Domain.Canonical.CanonicalJson.Canonicalize(System.Text.Encoding.UTF8.GetBytes(arguments)));
        }
        catch (Domain.Canonical.CanonicalJsonException)
        {
            return arguments;
        }
    }

    private static OperationId OperationOf(EventPayload payload) => payload is OpSucceeded succeeded ? succeeded.OperationId : ((OpFailed)payload).OperationId;

    private Ag1Exception Fail(ErrorCode code, string reason)
    {
        Failure ??= reason;
        return new Ag1Exception(code, $"The child {TypedId.Format(_id)} stopped: {reason}.");
    }

    private async Task CheckpointAsync(string summary)
    {
        if (_turn < 1)
        {
            return;
        }

        var checkpoint = new SubagentCheckpointed(_id, _turn, summary, [.. _receipts.TakeLast(MostReferences)]);
        if (_checkpointed)
        {
            await _parent.Journal.AppendAsync(new SubagentRunning(_id, _run), checkpoint).ConfigureAwait(false);
        }
        else
        {
            await _parent.Journal.AppendAsync(checkpoint).ConfigureAwait(false);
        }

        _checkpointed = true;
    }
}
