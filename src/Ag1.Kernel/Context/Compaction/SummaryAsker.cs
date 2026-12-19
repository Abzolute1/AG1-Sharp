using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Context.Compaction;

/// <summary>
/// One summary request (plan revision 48, C7; R2): the messages it is given with <c>submit_summary</c> alone offered, its budget reserved and
/// settled in batches of its own, and what came back. A request the provider found too long is said to have overflowed (audit 2026-12-02,
/// V14), so that the compaction can ask in smaller parts; one during which the session advanced is said to have advanced (R1).
/// </summary>
internal sealed class SummaryAsker
{
    private readonly ExecutionScope _scope;

    private readonly ISessionObserver? _observer;

    public SummaryAsker(ExecutionScope scope, int number, ISessionObserver? observer)
    {
        _scope = scope;
        Number = number;
        _observer = observer;
    }

    /// <summary>The next conversation request, which this compaction prepares.</summary>
    public int Number { get; }

    private SessionRecord Record => _scope.Record;

    /// <summary>Asks once for a summary of <paramref name="messages"/>, estimated at <paramref name="estimate"/> tokens.</summary>
    public async Task<Answer> AskAsync(IReadOnlyList<ModelMessage> messages, long estimate, CancellationToken cancellationToken)
    {
        ToolCatalogEntry entry = _scope.Ports.Catalog.Entries.First(static candidate => string.Equals(candidate.Name, KernelTools.SubmitSummary, StringComparison.Ordinal));
        // Sent with the room the summary's input leaves, at least the output floor and at most the session's limit (row D-P8-95).
        int window = _scope.Options.Context.WindowTokens;
        int ceiling = _scope.Options.MaxOutputTokens;
        int margin = Compiler.WorkingMemory.DefaultMargin(window);
        int floor = Compiler.WorkingMemory.FloorOf(ceiling);
        // A retry includes the validation problems. Split it before reserving budget or contacting the provider
        // when the additional instructions would take the room left for the answer.
        if (estimate > (long)window - margin - floor)
        {
            return Answer.Overflow;
        }

        int limit = Compiler.WorkingMemory.LimitFor(window, margin, estimate, floor, ceiling);
        var request = new ModelRequest(SystemPrompt.Text, messages, [entry.ToDefinition()], limit, _scope.Options.Effort);
        // One compaction can make several calls, including a validation retry or a split summary.
        using var allowance = new RequestAllowance(_scope.Ports, _scope.Options, Record.SessionId);
        await allowance.EnterAsync(cancellationToken).ConfigureAwait(false);
        BudgetReserved? reserved;
        try
        {
            reserved = BudgetGate.Request(Record, _scope.Ports, _scope.TurnId, estimate, limit);
        }
        catch (Ag1Exception unaffordable) when (unaffordable.Code == ErrorCodes.GoalBudgetExhausted)
        {
            return Answer.None;
        }

        if (reserved is not null)
        {
            await _scope.Journal.AppendAsync(reserved).ConfigureAwait(false);
        }

        StreamVersion sent = Record.Version;
        DateTimeOffset started = _scope.Ports.Time.GetUtcNow();
        var events = new List<ModelEvent>();
        ModelResponse response;
        try
        {
            await foreach (ModelEvent one in _scope.Ports.Model.StreamAsync(request, _scope.Options.Provider, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                events.Add(one);
            }

            response = _scope.Options.Renderer.Answer(events);
        }
        catch (Exception failure) when (!Unexpected.IsFatal(failure))
        {
            bool stale = await SettleAsync(sent, reserved, started, ResponseReader.Interrupted(events)).ConfigureAwait(false);
            if (failure is Ag1Exception failed)
            {
                return stale ? Answer.Advance : failed.Code.Class == ErrorClass.Capacity ? Answer.Overflow : Answer.None;
            }

            throw;
        }

        if (await SettleAsync(sent, reserved, started, response).ConfigureAwait(false))
        {
            return Answer.Advance;
        }

        if (response.Error is { } error)
        {
            return error.Class == ErrorClass.Capacity && ErrorCode.IsWellFormed(error.Code) ? Answer.Overflow : Answer.None;
        }

        return new Answer(response, Overflowed: false, Advanced: false);
    }

    /// <summary>Records the provider's charge and closes the goal reservation together. Returns whether the session advanced.</summary>
    private async Task<bool> SettleAsync(StreamVersion sent, BudgetReserved? reserved, DateTimeOffset started, ModelResponse response)
    {
        // A changed session invalidates the summary, not the provider's usage. Keep the check
        // before our own accounting batch so that billing alone never invalidates the answer.
        await _scope.Journal.RefreshAsync().ConfigureAwait(false);
        bool advanced = Record.Version != sent;
        if (advanced && (Record.OpenTurn is not { } turn || turn.Id != _scope.TurnId || turn.RequestsSent != Number - 1))
        {
            return true;
        }

        bool reported = response.InputTokens > 0 || response.OutputTokens > 0;
        var facts = new List<EventPayload>();
        if (_scope.Options.Metered is { } metered && (response.Error is null || reported))
        {
            facts.Add(UsageMeter.Usage(_scope.TurnId, Number, response, metered, started, _scope.Ports.Time) with { Source = ModelUsageSource.Summary });
        }

        if (reserved is not null)
        {
            EventPayload closing = response.Error is not null && !reported
                ? new BudgetUnresolved(reserved.ReservationId)
                : new BudgetSettled(reserved.ReservationId, BudgetArithmetic.Charge(response.InputTokens, response.OutputTokens, response.CachedInputRecorded ?? 0));
            facts.AddRange(BudgetBatches.Closing(Record, closing));
        }

        if (facts.Count != 0)
        {
            EventPayload[] batch = [.. facts];
            await _scope.Journal.AppendAsync(batch).ConfigureAwait(false);
            UsageMeter.Tell(_observer, Record.SessionId, batch);
            advanced |= Record.Version.Value != sent.Value + batch.Length;
        }

        return advanced;
    }

    /// <summary>What one summary request gave.</summary>
    /// <param name="Response">The answer; null when there is none.</param>
    /// <param name="Overflowed">Whether the provider found the request too long for its window.</param>
    /// <param name="Advanced">Whether the session advanced while the summary was written.</param>
    internal sealed record Answer(ModelResponse? Response, bool Overflowed, bool Advanced)
    {
        public static Answer None { get; } = new(null, Overflowed: false, Advanced: false);

        public static Answer Overflow { get; } = new(null, Overflowed: true, Advanced: false);

        public static Answer Advance { get; } = new(null, Overflowed: false, Advanced: true);
    }
}
