using System.Globalization;
using System.Text;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// A run's timeline (2026-12-10), as <c>ag1s session timeline</c> prints it, made from the session's journal events alone: one entry per
/// turn's start and end, per answered model request, per retry, rebase, compaction and repetition-guard block, and per change of the
/// goal's state, each with its journal time; then the totals. Nothing is estimated here: every figure is one an event recorded.
/// </summary>
internal static class Timeline
{
    /// <summary>The event types the timeline reads; any other event of the session is passed over.</summary>
    private static readonly HashSet<string> Read = new(StringComparer.Ordinal)
    {
        EventTypes.SessionCreated, EventTypes.SessionSuspended, EventTypes.SessionResumed, EventTypes.SessionClosed,
        EventTypes.TurnStarted, EventTypes.TurnModelRequested, EventTypes.TurnModelResponded, EventTypes.TurnRetryScheduled, EventTypes.TurnEnded,
        EventTypes.ModelUsageRecorded, EventTypes.ContextRebased,
        EventTypes.CompactionReserved, EventTypes.CompactionActivated, EventTypes.CompactionAbandoned, EventTypes.GuardBlocked,
        EventTypes.GoalStarted, EventTypes.GoalPlanSubmitted, EventTypes.PlanAccepted, EventTypes.PlanRejected, EventTypes.GoalVerifying,
        EventTypes.GoalExecuting, EventTypes.GoalCommitting, EventTypes.GoalCompleted, EventTypes.GoalReviewRequired, EventTypes.GoalCommitRejected,
        EventTypes.GoalStalled, EventTypes.GoalResumed, EventTypes.GoalPaused, EventTypes.GoalReviewAccepted, EventTypes.GoalReviewReturned,
        EventTypes.GoalAbandoned,
    };

    /// <summary>The timeline of <paramref name="session"/> from its events, oldest first.</summary>
    public static TimelineBody Of(SessionId session, IReadOnlyList<JournalEventBody> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var decoded = new List<(JournalEventBody Stored, EventPayload Payload)>(events.Count);
        foreach (JournalEventBody one in events.Where(one => Read.Contains(one.Type)))
        {
            decoded.Add((one, SessionEvents.Read<EventPayload>(one)));
        }

        // Each request's usage is written in the batch of its answer and its send before it: both are read first, so that the answer's
        // entry has them wherever in the batch they stand.
        var usage = new Dictionary<(TurnId, int), ModelUsageRecorded>();
        var sent = new Dictionary<(TurnId, int), DateTimeOffset>();
        foreach ((JournalEventBody stored, EventPayload payload) in decoded)
        {
            if (payload is ModelUsageRecorded { Source: ModelUsageSource.Answer } used)
            {
                // Before calls carried their source, a follow-up decision could repeat the answer's number.
                usage.TryAdd((used.TurnId, used.Request), used);
            }
            else if (payload is TurnModelRequested requested)
            {
                sent.TryAdd((requested.TurnId, requested.Request), stored.OccurredUtc);
            }
        }

        var builder = new Builder(session, decoded.Count == 0 ? null : decoded[0].Stored.OccurredUtc, usage, sent);
        foreach ((JournalEventBody stored, EventPayload payload) in decoded)
        {
            builder.Add(stored, payload);
        }

        return builder.Body(decoded.Count == 0 ? null : decoded[^1].Stored.OccurredUtc);
    }

    /// <summary>The timeline as text: a header, one line per entry with its time and its offset from the first, and the totals.</summary>
    public static string Text(TimelineBody timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        var text = new StringBuilder();
        TimelineTotalsBody totals = timeline.Totals;
        text.Append(CultureInfo.InvariantCulture, $"session {timeline.SessionId}: {Count(totals.Turns, "turn")}, {Count(totals.Requests, "request")}");
        if (timeline.FirstUtc is { } first && timeline.LastUtc is { } last)
        {
            text.Append(CultureInfo.InvariantCulture, $", {first:yyyy-MM-dd HH:mm:ss}Z to {last:yyyy-MM-dd HH:mm:ss}Z ({Durations.Clock((long)(last - first).TotalMilliseconds)})");
        }

        text.Append("\ntime (UTC)  since    what\n");
        foreach (TimelineEntryBody entry in timeline.Entries)
        {
            text.Append(CultureInfo.InvariantCulture, $"{entry.AtUtc:HH:mm:ss}    {Durations.Clock(entry.OffsetMs),7}  {Label(entry.Kind),-10}  ").Append(Sanitizer.Clean(entry.Text).ReplaceLineEndings(" ")).Append('\n');
        }

        return text.Append(Totals(totals)).ToString();
    }

    /// <summary>The totals' lines.</summary>
    private static string Totals(TimelineTotalsBody totals)
    {
        var text = new StringBuilder("totals\n");
        text.Append(CultureInfo.InvariantCulture, $"  turns         {totals.Turns}{Grouped(totals.TurnOutcomes)}\n");
        text.Append(CultureInfo.InvariantCulture, $"  requests      {totals.Requests}, {N(totals.InputTokens)} tokens in (cached {N(totals.CachedTokens)}, written to the cache {N(totals.CacheWriteTokens)}), {N(totals.OutputTokens)} out (reasoning {N(totals.ReasoningTokens)}), {Durations.Text(totals.RequestMs)} waiting for answers\n");
        text.Append(CultureInfo.InvariantCulture, $"  retries       {totals.Retries}{Grouped(totals.RetryCodes)}\n");
        text.Append(CultureInfo.InvariantCulture, $"  rebases       {totals.Rebases}{Grouped(totals.RebaseReasons)}{(totals.CacheLostTokens > 0 ? $", about {N(totals.CacheLostTokens)} tokens the cache lost" : string.Empty)}\n");
        text.Append(CultureInfo.InvariantCulture, $"  compactions   {totals.Compactions} activated, {totals.CompactionsAbandoned} abandoned\n");
        text.Append(CultureInfo.InvariantCulture, $"  guard blocks  {totals.GuardBlocks}{Grouped(totals.GuardTools)}\n");
        text.Append(CultureInfo.InvariantCulture, $"  goal stalls   {totals.GoalStalls}{Grouped(totals.StallReasons)}\n");
        return text.ToString();
    }

    private static string Label(string kind) => kind[..kind.IndexOf('.', StringComparison.Ordinal)] switch
    {
        "turn" => "turn",
        "request" => kind is TimelineKinds.Retry ? "retry" : "request",
        "context" => "rebase",
        "compaction" => "compaction",
        "guard" => "guard",
        "goal" or "plan" => "goal",
        _ => "session",
    };

    private static string Grouped(IReadOnlyDictionary<string, int> counts) =>
        counts.Count == 0 ? string.Empty : " (" + string.Join(", ", counts.OrderByDescending(static pair => pair.Value).ThenBy(static pair => pair.Key, StringComparer.Ordinal).Select(static pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Key} {pair.Value}"))) + ")";

    private static string Count(int count, string what) => string.Create(CultureInfo.InvariantCulture, $"{count} {what}{(count == 1 ? string.Empty : "s")}");

    internal static string N(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>A name in camel case, as the JSON spells outcomes, reasons and classes.</summary>
    internal static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>Why a turn ended, in words, from its outcome.</summary>
    internal static string Why(TurnOutcome outcome) => outcome switch
    {
        TurnOutcome.EndTurn => "the model finished its answer",
        TurnOutcome.MaxTokens => "an answer reached its output token limit",
        TurnOutcome.Refusal => "the model declined to answer",
        TurnOutcome.Cancelled => "it was stopped (a stop, a pause or a goal's cancel)",
        TurnOutcome.RequestLimit => "it made as many model requests as one turn may",
        // The journal keeps no cause of a failed turn (its schema stays 18); the Host's log has one line of it since 2026-12-13.
        TurnOutcome.Failed => "it could not go on: the provider failed, or an invariant did not hold ('ag1s host logs' says which)",
        TurnOutcome.Interrupted => "the Host stopped while it was open, and recovery ended it",
        _ => outcome.ToString(),
    };

    /// <summary>Gathers the entries and the totals, event by event.</summary>
    private sealed class Builder(SessionId session, DateTimeOffset? first, Dictionary<(TurnId, int), ModelUsageRecorded> usage, Dictionary<(TurnId, int), DateTimeOffset> sent)
    {
        private readonly List<TimelineEntryBody> _entries = [];
        private readonly Dictionary<TurnId, (int Number, DateTimeOffset At, int Requests)> _turns = [];
        private readonly Dictionary<string, int> _outcomes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _retryCodes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _rebaseReasons = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _guardTools = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _stallReasons = new(StringComparer.Ordinal);
        private int _requests;
        private long _input;
        private long _cached;
        private long _written;
        private long _output;
        private long _reasoning;
        private long _requestMs;
        private int _retries;
        private long _cacheLost;
        private int _compactions;
        private int _abandoned;

        public void Add(JournalEventBody stored, EventPayload payload)
        {
            switch (payload)
            {
                case TurnStarted started:
                    _turns[started.TurnId] = (_turns.Count + 1, stored.OccurredUtc, 0);
                    Add(New(stored, TimelineKinds.TurnStarted, string.Create(CultureInfo.InvariantCulture, $"turn {_turns.Count} {started.TurnId} started {StartedBy(started.GoalTurn)}"), started.TurnId) with { GoalTurn = started.GoalTurn });
                    break;
                case TurnModelResponded responded:
                    Request(stored, responded);
                    break;
                case TurnRetryScheduled retry:
                    _retries++;
                    Bump(_retryCodes, retry.Code);
                    Add(New(stored, TimelineKinds.Retry, string.Create(CultureInfo.InvariantCulture, $"request {Where(retry.TurnId, retry.Request)} failed ({Camel(retry.Class.ToString())} {retry.Code}); attempt {retry.Attempt} after {Durations.Text(retry.DelayMs)}"), retry.TurnId, retry.Request) with
                    {
                        Attempt = retry.Attempt,
                        DelayMs = retry.DelayMs,
                        ErrorClass = Camel(retry.Class.ToString()),
                        Code = retry.Code,
                    });
                    break;
                case TurnEnded ended:
                    End(stored, ended);
                    break;
                case ContextRebased rebased:
                    Rebase(stored, rebased);
                    break;
                case CompactionReserved reserved:
                    Add(New(stored, TimelineKinds.CompactionStarted, $"compaction {reserved.CompactionId} started: the conversation is summarised", compaction: reserved.CompactionId.ToString()));
                    break;
                case CompactionActivated activated:
                    _compactions++;
                    Add(New(stored, TimelineKinds.CompactionActivated, string.Create(CultureInfo.InvariantCulture, $"compaction {activated.CompactionId} activated: messages up to {activated.CutSeq} summarised, kept from {activated.KeptFromSeq}"), compaction: activated.CompactionId.ToString()));
                    break;
                case CompactionAbandoned abandoned:
                    _abandoned++;
                    Add(New(stored, TimelineKinds.CompactionAbandoned, $"compaction {abandoned.CompactionId} abandoned: {abandoned.Reason}", compaction: abandoned.CompactionId.ToString()) with { Reason = abandoned.Reason });
                    break;
                case GuardBlocked blocked:
                    Bump(_guardTools, blocked.Tool);
                    Add(New(stored, TimelineKinds.GuardBlocked, $"the repetition guard blocked a {blocked.Tool} call it had seen twice with the same result") with { Tool = blocked.Tool });
                    break;
                default:
                    Other(stored, payload);
                    break;
            }
        }

        private void Request(JournalEventBody stored, TurnModelResponded responded)
        {
            _requests++;
            if (_turns.TryGetValue(responded.TurnId, out var turn))
            {
                _turns[responded.TurnId] = turn with { Requests = turn.Requests + 1 };
            }

            ModelUsageRecorded? used = usage.GetValueOrDefault((responded.TurnId, responded.Request));
            long? took = sent.TryGetValue((responded.TurnId, responded.Request), out DateTimeOffset at) ? Math.Max(0, (long)(stored.OccurredUtc - at).TotalMilliseconds) : null;
            long cached = used?.CacheRead ?? responded.CachedInputTokens ?? 0;
            _input += responded.InputTokens;
            _cached += cached;
            _written += used?.CacheWrite ?? 0;
            _output += responded.OutputTokens;
            _reasoning += used?.Reasoning ?? 0;
            _requestMs += took ?? 0;
            string writes = used is { CacheWrite: > 0 } ? ", written " + N(used.CacheWrite) : string.Empty;
            string reasoning = used is { Reasoning: > 0 } ? " (reasoning " + N(used.Reasoning) + ")" : string.Empty;
            Add(New(stored, TimelineKinds.Request, string.Create(CultureInfo.InvariantCulture, $"#{_requests} {Where(responded.TurnId, responded.Request)}  {(took is { } ms ? Durations.Text(ms) : "time not known")}  in {N(responded.InputTokens)} (cached {N(cached)}{writes})  out {N(responded.OutputTokens)}{reasoning}  stop {Camel(responded.Stop.ToString())}"), responded.TurnId, responded.Request) with
            {
                Number = _requests,
                DurationMs = took,
                InputTokens = responded.InputTokens,
                CachedTokens = cached,
                CacheWriteTokens = used?.CacheWrite,
                FreshInputTokens = used?.FreshInput,
                OutputTokens = responded.OutputTokens,
                ReasoningTokens = used?.Reasoning,
                Stop = Camel(responded.Stop.ToString()),
            });
        }

        private void End(JournalEventBody stored, TurnEnded ended)
        {
            string outcome = Camel(ended.Outcome.ToString());
            Bump(_outcomes, outcome);
            (int number, DateTimeOffset at, int requests) = _turns.TryGetValue(ended.TurnId, out var turn) ? turn : (0, stored.OccurredUtc, 0);
            long took = Math.Max(0, (long)(stored.OccurredUtc - at).TotalMilliseconds);
            Add(New(stored, TimelineKinds.TurnEnded, string.Create(CultureInfo.InvariantCulture, $"turn {number} ended {outcome} after {Durations.Text(took)} and {requests} request{(requests == 1 ? string.Empty : "s")}: {Why(ended.Outcome)}"), ended.TurnId) with
            {
                DurationMs = took,
                Outcome = outcome,
                Requests = requests,
            });
        }

        private void Rebase(JournalEventBody stored, ContextRebased rebased)
        {
            string reason = Camel(rebased.Reason.ToString());
            Bump(_rebaseReasons, reason);
            _cacheLost += rebased.Rewrite?.CacheLostTokens ?? 0;
            string lost = rebased.Rewrite is { } rewrite ? string.Create(CultureInfo.InvariantCulture, $"; about {N(rewrite.CacheLostTokens)} tokens the cache lost ({Camel(rewrite.Trigger.ToString())})") : string.Empty;
            Add(New(stored, TimelineKinds.Rebased, string.Create(CultureInfo.InvariantCulture, $"request {Where(rebased.TurnId, rebased.Request)} rewrites what was sent ({reason}): history {N(rebased.TokensBefore)} > {N(rebased.TokensAfter)} tokens, {rebased.FirstChangedIndex} messages unchanged{lost}"), rebased.TurnId, rebased.Request) with
            {
                Reason = reason,
                TokensBefore = rebased.TokensBefore,
                TokensAfter = rebased.TokensAfter,
                CacheLostTokens = rebased.Rewrite?.CacheLostTokens,
            });
        }

        /// <summary>The session's own changes and the goal's.</summary>
        private void Other(JournalEventBody stored, EventPayload payload)
        {
            (string kind, string text, string? reason) = payload switch
            {
                SessionCreated => (TimelineKinds.SessionCreated, "session created", (string?)null),
                SessionSuspended suspended => (TimelineKinds.SessionSuspended, $"session suspended ({Camel(suspended.Reason.ToString())})", Camel(suspended.Reason.ToString())),
                SessionResumed => (TimelineKinds.SessionResumed, "session resumed", null),
                SessionClosed => (TimelineKinds.SessionClosed, "session closed", null),
                GoalStarted goal => (TimelineKinds.GoalStarted, $"goal {goal.GoalId} started ({Camel(goal.Mode.ToString())}{RigorousWords(goal)}): {Cut(goal.Objective)}", null),
                GoalPlanSubmitted => (TimelineKinds.GoalPlanSubmitted, "goal's plan submitted: it waits for the owner's approval", null),
                PlanAccepted => (TimelineKinds.PlanAccepted, "goal's plan accepted: the goal is worked on", null),
                PlanRejected rejected => (TimelineKinds.PlanRejected, "goal's plan rejected" + (rejected.Reason is { Length: > 0 } said ? ": " + Cut(said) : string.Empty), rejected.Reason),
                GoalVerifying => (TimelineKinds.GoalVerifying, "goal checking its work", null),
                GoalExecuting => (TimelineKinds.GoalExecuting, "goal back at work", null),
                GoalCommitting => (TimelineKinds.GoalCommitting, "goal completing: its completion is checked", null),
                GoalCompleted => (TimelineKinds.GoalCompleted, "goal completed", null),
                GoalReviewRequired review => (TimelineKinds.GoalReviewRequired, "goal waits for the owner's review: " + string.Join(", ", review.Reasons.Select(static one => Camel(one.ToString()))), string.Join(",", review.Reasons.Select(static one => Camel(one.ToString())))),
                GoalCommitRejected rejected => (TimelineKinds.GoalCommitRejected, $"goal's completion refused ({Camel(rejected.Reason.ToString())}): back at work", Camel(rejected.Reason.ToString())),
                GoalStalled stalled => (TimelineKinds.GoalStalled, "goal stalled: " + GoalStates.Reason(Camel(stalled.Reason.ToString())) + (stalled.Needed is { } needed ? $" (its next request needed {N(needed)} tokens)" : string.Empty), Camel(stalled.Reason.ToString())),
                GoalResumed resumed => (TimelineKinds.GoalResumed, "goal resumed by the owner" + (resumed.Budgets is null ? string.Empty : ", with new limits"), null),
                GoalPaused { ContinuationRefused: true } => (TimelineKinds.GoalPaused, "goal paused because the next automatic turn could not start", null),
                GoalPaused => (TimelineKinds.GoalPaused, "goal paused by the owner", null),
                GoalReviewAccepted => (TimelineKinds.GoalReviewAccepted, "goal accepted by the owner's review: completed", null),
                GoalReviewReturned => (TimelineKinds.GoalReviewReturned, "goal returned to the work by the owner's review", null),
                GoalAbandoned abandoned => (TimelineKinds.GoalAbandoned, "goal abandoned: " + Cut(abandoned.Reason), abandoned.Reason),
                _ => (string.Empty, string.Empty, null),
            };
            if (kind.Length == 0)
            {
                return;
            }

            if (payload is GoalStalled stall)
            {
                Bump(_stallReasons, Camel(stall.Reason.ToString()));
            }

            Add(New(stored, kind, text) with { Reason = reason });
        }

        /// <summary>A new entry of the event, with its turn's number when the turn is known.</summary>
        private TimelineEntryBody New(JournalEventBody stored, string kind, string text, TurnId? turn = null, int? request = null, string? compaction = null) =>
            new(stored.Seq, stored.OccurredUtc, first is { } start ? Math.Max(0, (long)(stored.OccurredUtc - start).TotalMilliseconds) : 0, kind, text)
            {
                TurnId = turn?.ToString(),
                Turn = turn is { } id && _turns.TryGetValue(id, out var known) ? known.Number : null,
                Request = request,
                CompactionId = compaction,
            };

        private void Add(TimelineEntryBody entry) => _entries.Add(entry);

        private string Where(TurnId turn, int request) =>
            _turns.TryGetValue(turn, out var known) ? string.Create(CultureInfo.InvariantCulture, $"{known.Number}/{request}") : string.Create(CultureInfo.InvariantCulture, $"?/{request}");

        private static string StartedBy(int? goalTurn) => goalTurn switch
        {
            null => "by a prompt",
            1 => "with the goal (goal turn 1)",
            { } n => string.Create(CultureInfo.InvariantCulture, $"by the harness to carry the goal on (goal turn {n})"),
        };

        /// <summary>
        /// What a rigorous goal's start pinned (2026-12-10): its strength checks, or that none applies, and its review; nothing for any other
        /// goal.
        /// </summary>
        private static string RigorousWords(GoalStarted goal) =>
            goal.Rigorous != true ? string.Empty
            : (goal.Verifiers.Where(static pinned => pinned.Kind == VerifierKind.Strength).Select(static pinned => pinned.VerifierId).ToList() is { Count: > 0 } strength
                ? ", rigorous: " + string.Join(", ", strength) + " pinned"
                : ", rigorous: no strength check applies to its verifiers")
            + (goal.Verifiers.Any(static pinned => pinned.Kind == VerifierKind.Review) ? ", review pinned" : string.Empty);

        private static string Cut(string text)
        {
            string line = text.ReplaceLineEndings(" ").Trim();
            return line.Length <= 120 ? line : line[..119].TrimEnd() + "…";
        }

        private static void Bump(Dictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;

        public TimelineBody Body(DateTimeOffset? last) => new(
            session.ToString(),
            first,
            last,
            _entries,
            new TimelineTotalsBody(
                _turns.Count, _outcomes, _requests, _input, _cached, _written, _output, _reasoning, _requestMs,
                _retries, _retryCodes, _rebaseReasons.Values.Sum(), _rebaseReasons, _cacheLost, _compactions, _abandoned,
                _guardTools.Values.Sum(), _guardTools, _stallReasons.Values.Sum(), _stallReasons));
    }

}
