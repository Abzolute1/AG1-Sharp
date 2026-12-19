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

    public SummaryAsker(ExecutionScope scope) => _scope = scope;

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
        ModelResponse response;
        try
        {
            var events = new List<ModelEvent>();
            await foreach (ModelEvent one in _scope.Ports.Model.StreamAsync(request, _scope.Options.Provider, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                events.Add(one);
            }

            response = _scope.Options.Renderer.Answer(events);
            if (response.Error is { } error)
            {
                throw new ProviderException(ErrorCode.IsWellFormed(error.Code) ? new ErrorCode(error.Code, error.Class) : ErrorCodes.ProviderResponseMalformed, "The model provider reported an error instead of a summary.");
            }
        }
        catch (Ag1Exception failed)
        {
            if (reserved is not null)
            {
                // Sent and never answered with its usage: charged in full (contract 11).
                await _scope.Journal.AppendAsync(BudgetBatches.Closing(Record, new BudgetUnresolved(reserved.ReservationId))).ConfigureAwait(false);
            }

            return failed.Code.Class == ErrorClass.Capacity ? Answer.Overflow : Answer.None;
        }

        // Whatever entered the stream since the request was made would not be in the summary (R1).
        await _scope.Journal.RefreshAsync().ConfigureAwait(false);
        if (Record.Version != sent)
        {
            return Answer.Advance;
        }

        if (reserved is not null)
        {
            await _scope.Journal.AppendAsync(BudgetBatches.Closing(Record, new BudgetSettled(reserved.ReservationId, BudgetArithmetic.Charge(response.InputTokens, response.OutputTokens, response.CachedInputRecorded ?? 0)))).ConfigureAwait(false);
        }

        return new Answer(response, Overflowed: false, Advanced: false);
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
