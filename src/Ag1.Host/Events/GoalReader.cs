using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Journal.Rows;

namespace Ag1.Host.Events;

/// <summary>
/// Answers <c>goal.read</c> (plan revision 165, row D-P8-87) from the journal alone: the session's latest goal from its projection
/// row, what it spent from its budget entries, the time its wall clock counted as the journal counts it, and each pinned verifier's
/// latest receipt of the goal. It writes nothing and decides nothing: a goal completes only as the Kernel and the journal decide.
/// </summary>
internal sealed class GoalReader(JournalReader reader, TimeProvider time)
{
    /// <summary>
    /// Whether the Host runs work it was sent for a session, the turns that carry its goal on included, between them as well (plan
    /// revision 171); null counts only the turn the journal holds open.
    /// </summary>
    public Func<SessionId, bool>? Running { get; init; }

    /// <summary>The session's latest goal, active or ended; none when it never had one.</summary>
    /// <exception cref="Ag1Exception">The session does not exist.</exception>
    public async Task<GoalStatusBody> ReadAsync(GoalReadBody read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (await reader.FindSessionAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {read.SessionId} does not exist.");
        }

        if (await reader.FindLatestGoalAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is not { } goal)
        {
            return new GoalStatusBody();
        }

        IReadOnlyList<BudgetEntryRow> entries = await reader.ListBudgetAsync(goal.GoalId, cancellationToken).ConfigureAwait(false);
        (long elapsed, bool running) = await reader.ReadGoalClockAsync(goal, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        bool turnOpen = Running?.Invoke(read.SessionId) == true || await reader.FindOpenTurnAsync(read.SessionId, cancellationToken).ConfigureAwait(false) is not null;
        long lastChange = await reader.FindLastGoalChangeAsync(goal, cancellationToken).ConfigureAwait(false);
        List<GoalVerifierBody> verifiers = [];
        IReadOnlyList<ReceiptRow> receipts = await reader.ListReceiptsAsync(read.SessionId, cancellationToken).ConfigureAwait(false);
        foreach ((string id, string kind) in Pinned(goal.Verifiers))
        {
            verifiers.Add(await VerifierAsync(id, kind, receipts.LastOrDefault(receipt => receipt.GoalId == goal.GoalId && string.Equals(receipt.VerifierId, id, StringComparison.Ordinal)), lastChange, cancellationToken).ConfigureAwait(false));
        }

        (DateTimeOffset? endedUtc, string? endReason) = goal.OutcomeSeq is { } outcome ? await EndAsync(outcome, cancellationToken).ConfigureAwait(false) : (null, null);
        bool ended = goal.Phase is GoalPhase.Completed or GoalPhase.Abandoned;
        (int Count, TurnOutcome? Last) turns = await reader.CountGoalTurnsAsync(goal, cancellationToken).ConfigureAwait(false);
        return new GoalStatusBody(new GoalStateBody(
            // Whole, as the goal's start took them, so that the tracker can show all of it (row D-P8-119): the journal bounds them together
            // by what one goal can hold, far under what one message of the pipe carries.
            goal.Objective,
            [.. Strings(goal.Criteria)],
            goal.Mode == GoalMode.PlanFirst ? GoalModes.PlanFirst : GoalModes.Direct,
            Camel(goal.Phase.ToString()),
            Limits(goal.Budgets),
            Spent(entries, elapsed),
            running && !ended,
            turnOpen,
            verifiers,
            goal.StartedUtc,
            goal.Phase != GoalPhase.Stalled ? null : goal.StallReason is { } reason ? Camel(reason.ToString()) : await PauseReasonAsync(goal, cancellationToken).ConfigureAwait(false),
            endedUtc,
            endReason is null ? null : TaskReader.Cut(endReason),
            turns.Count,
            turns.Last is { } last ? Camel(last.ToString()) : null));
    }

    /// <summary>The stall reason <c>goal.read</c> gives a goal the owner paused, which is stalled with no reason of its own (row D-P8-115).</summary>
    public const string Paused = "paused";

    private async Task<string> PauseReasonAsync(GoalRow goal, CancellationToken cancellationToken)
    {
        IReadOnlyList<Domain.Ports.JournalEvent> read = await reader.ReadAsync(goal.LastSeq, 1, cancellationToken).ConfigureAwait(false);
        return read.Count == 1 && EventRegistry.Decode(read[0].Type, read[0].SchemaVersion, read[0].Payload.Span) is GoalPaused { ContinuationRefused: true } paused
            && paused.GoalId == goal.GoalId ? "continuationRefused" : Paused;
    }

    /// <summary>A goal's limits on the wire (row D-P8-115): a dimension without a limit is left out.</summary>
    internal static GoalBudgetBody Limits(GoalBudgets limits) => new(
        limits.LimitsTokens ? limits.Tokens : null,
        limits.LimitsTime ? limits.WallClockMs : null,
        limits.LimitsToolCalls ? limits.ToolCalls : null,
        limits.LimitsRequests ? limits.ModelRequests : null);

    /// <summary>A name in camel case, as the wire spells phases, reasons and statuses.</summary>
    internal static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>
    /// What the goal spent, as the ledger counts it (P4.4 contract 11): a settled reservation its reported tokens, any other its
    /// reserved ones; every reservation its one call or request; and the time its clock counted.
    /// </summary>
    internal static GoalBudgetBody Spent(IReadOnlyList<BudgetEntryRow> entries, long elapsedMs)
    {
        long tokens = 0;
        int tools = 0, requests = 0;
        foreach (BudgetEntryRow entry in entries)
        {
            tokens += entry.State == BudgetState.Settled && entry.SettledTokens is { } settled ? settled : entry.ReservedTokens;
            tools += entry.Kind == BudgetKind.ToolCall ? 1 : 0;
            requests += entry.Kind == BudgetKind.ModelRequest ? 1 : 0;
        }

        return new GoalBudgetBody(tokens, Math.Max(0, elapsedMs), tools, requests);
    }

    /// <summary>The verifiers pinned at the goal's start, from the canonical JSON array its row keeps: each one's id and kind.</summary>
    internal static IEnumerable<(string Id, string Kind)> Pinned(string verifiers)
    {
        using JsonDocument document = JsonDocument.Parse(verifiers);
        List<(string, string)> pinned = [];
        foreach (JsonElement verifier in document.RootElement.EnumerateArray())
        {
            string id = verifier.TryGetProperty("verifierId", out JsonElement named) ? named.GetString() ?? string.Empty : string.Empty;
            string kind = verifier.TryGetProperty("kind", out JsonElement kinded) && kinded.ValueKind == JsonValueKind.String ? Camel(kinded.GetString()!) : "test";
            if (id.Length > 0)
            {
                pinned.Add((id, kind));
            }
        }

        return pinned;
    }

    private static IEnumerable<string> Strings(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateArray().Where(static item => item.ValueKind == JsonValueKind.String).Select(static item => item.GetString()!)];
    }

    /// <summary>
    /// A verifier with its latest receipt of the goal: stale when a change of the workspace under the goal started after its check was
    /// proposed, as the Kernel judges a receipt current (G8).
    /// </summary>
    private async Task<GoalVerifierBody> VerifierAsync(string id, string kind, ReceiptRow? latest, long lastChange, CancellationToken cancellationToken)
    {
        if (latest is null)
        {
            return new GoalVerifierBody(id, kind, "notRun");
        }

        long checkSeq = await reader.FindOperationAsync(latest.OperationId, cancellationToken).ConfigureAwait(false) is { } check ? check.ProposedSeq.Value : latest.RecordedSeq.Value;
        IReadOnlyList<Domain.Ports.JournalEvent> recorded = await reader.ReadAsync(latest.RecordedSeq, 1, cancellationToken).ConfigureAwait(false);
        DateTimeOffset? at = recorded.Count > 0 ? recorded[0].OccurredUtc : null;
        return new GoalVerifierBody(id, kind, Camel(latest.Status.ToString()), at, lastChange > checkSeq);
    }

    /// <summary>When the goal ended, and why it was abandoned when it was, from the event that ended it.</summary>
    private async Task<(DateTimeOffset?, string?)> EndAsync(Seq outcome, CancellationToken cancellationToken)
    {
        IReadOnlyList<Domain.Ports.JournalEvent> read = await reader.ReadAsync(outcome, 1, cancellationToken).ConfigureAwait(false);
        if (read.Count == 0)
        {
            return (null, null);
        }

        Domain.Ports.JournalEvent ending = read[0];
        string? reason = EventRegistry.Decode(ending.Type, ending.SchemaVersion, ending.Payload.Span) is GoalAbandoned abandoned ? abandoned.Reason : null;
        return (ending.OccurredUtc, reason);
    }
}
