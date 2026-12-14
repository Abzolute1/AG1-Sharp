using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Retry;

/// <summary>
/// AC-5.07 in a turn (P5.4 contract 9; plan revision 64, design notes C3): a transient
/// failure sends the same compiled request again after the policy's wait, on the fake clock and under seed 42; anything
/// else surfaces at once; the wait ends with the turn's cancellation without the clock moving.
/// </summary>
public sealed class TurnRetryTests
{
    private const string Busy = "AG1-PRV-017";
    private const string Partial = "PARTIAL-ANSWER-7B";

    private static readonly IReadOnlyList<ModelEvent> Refused = [new Error(ErrorClass.Transient, Busy)];

    private static readonly Error Truncated = new(ErrorClass.External, ErrorCodes.ProviderStreamTruncated.Value);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_transient_failures_are_retried_after_741_then_319_ms_with_the_same_request_and_the_third_answer_stands()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Refused, Refused, ModelScript.Say("Done."));
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 741);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 319);
        TurnResult result = await turn;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.EndTurn, 1, "Done."), (result.Outcome, result.Requests, result.FinalText));
        Assert.Equal(
            [new TurnRetryScheduled(result.TurnId, 1, 2, 741, ErrorClass.Transient, Busy), new TurnRetryScheduled(result.TurnId, 1, 3, 319, ErrorClass.Transient, Busy)],
            events.OfType<TurnRetryScheduled>());
        Assert.Empty(events.OfType<TurnResponseDiscarded>());
        Assert.Equal((1, 1, 1), (events.OfType<ContextCompiled>().Count(), events.OfType<TurnModelRequested>().Count(), events.OfType<TurnModelResponded>().Count()));
        Assert.Equal(3, bench.Model.Requests.Count);
        Assert.Empty(RequestBytes.Differences(bench.Model.Requests[0], bench.Model.Requests[1]));
        Assert.Empty(RequestBytes.Differences(bench.Model.Requests[0], bench.Model.Requests[2]));
        Assert.Equal([TimeSpan.FromMilliseconds(741), TimeSpan.FromMilliseconds(319)], clock.Set);
    }

    [Fact]
    public async Task An_answer_a_failure_cut_short_is_named_as_discarded_and_never_reaches_the_context()
    {
        IReadOnlyList<ModelEvent> cut = [new TextDelta(Partial), new Error(ErrorClass.Transient, Busy)];
        await using KernelBench bench = await KernelBench.CreateAsync(cut, ModelScript.Say("Done."), ModelScript.Say("Still here."));
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 741);
        TurnResult result = await turn;
        await session.PromptAsync("again", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        byte[] stored = ModelCodec.EncodeEvents(cut);
        TurnResponseDiscarded discarded = Assert.Single(events.OfType<TurnResponseDiscarded>());
        Assert.Equal(new TurnResponseDiscarded(result.TurnId, 1, 1, Sha256Digest.Compute(stored), stored.Length), discarded);
        int at = events.ToList().IndexOf(discarded);
        Assert.Equal(new TurnRetryScheduled(result.TurnId, 1, 2, 741, ErrorClass.Transient, Busy), events[at + 1]);
        Assert.Equal("Done.", result.FinalText);
        Assert.DoesNotContain(
            bench.Model.Requests[^1].Messages,
            message => Encoding.UTF8.GetString(ModelCodec.EncodeMessage(message)).Contains(Partial, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_text_of_an_attempt_that_failed_is_withdrawn_before_the_retry_sends_the_answer_anew()
    {
        // Audit 2026-12-02, P13: whoever showed the cut answer is told before any text of the next attempt.
        IReadOnlyList<ModelEvent> cut = [new TextDelta(Partial), new Error(ErrorClass.Transient, Busy)];
        await using KernelBench bench = await KernelBench.CreateAsync(cut, ModelScript.Say("Done."));
        var observer = new RecordingObserver();
        bench.Observer = observer;
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 741);
        TurnResult result = await turn;

        Assert.Equal("Done.", result.FinalText);
        Assert.Equal([Partial, "retry 2", "Done."], observer.Stream);
    }

    [Fact]
    public async Task The_fourth_transient_failure_surfaces_with_the_providers_code()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Refused, Refused, Refused, Refused);
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 741);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 319);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 1_114);
        TurnResult result = await turn;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.Failed, Busy, ErrorClass.Transient), (result.Outcome, result.Error?.Value, result.Error?.Class));
        Assert.Equal([2, 3, 4], events.OfType<TurnRetryScheduled>().Select(static retry => retry.Attempt));
        Assert.Equal(4, bench.Model.Requests.Count);
        Assert.Equal(new TurnEnded(result.TurnId, TurnOutcome.Failed), events[^1]);
    }

    [Fact]
    public async Task Thinking_that_repeats_itself_is_stopped_and_asked_again_and_the_next_answer_stands()
    {
        // The live campaign of 2026-12-04: the local model thought "Let me read it." for 32,768 tokens and the turn ended with nothing.
        IReadOnlyList<ModelEvent> looping = [.. Enumerable.Range(0, 200).Select(static _ => (ModelEvent)new ThinkingDelta("Let me read it.\n\nOK, I'll read the module file.\n\n")), new Stop(StopReason.MaxTokens)];
        await using KernelBench bench = await KernelBench.CreateAsync(looping, ModelScript.Say("Done."));
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 741);
        TurnResult result = await turn;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.EndTurn, "Done."), (result.Outcome, result.FinalText));
        Assert.Single(events.OfType<TurnResponseDiscarded>());
        Assert.Equal(ErrorCodes.ModelThinkingLooped.Value, Assert.Single(events.OfType<TurnRetryScheduled>()).Code);
        Assert.Equal(2, bench.Model.Requests.Count);
    }

    [Fact]
    public async Task A_stream_that_ended_before_its_last_event_is_asked_again_its_half_call_never_runs_and_one_answer_is_shown()
    {
        // The second live campaign of 2026-12-04 (D-P8-73): a cut stream failed the turn although nothing of it had been acted on.
        IReadOnlyList<ModelEvent> cut = [new TextDelta(Partial), new ToolCallStart("call_1", "write"), new ToolCallArgsDelta("call_1", """{"path":"half"""), Truncated];
        await using KernelBench bench = await KernelBench.CreateAsync(cut, ModelScript.Say("Done."));
        var observer = new RecordingObserver();
        bench.Observer = observer;
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 741);
        TurnResult result = await turn;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.EndTurn, "Done."), (result.Outcome, result.FinalText));
        Assert.Empty(events.OfType<OpProposed>());
        Assert.Single(events.OfType<TurnResponseDiscarded>());
        Assert.Equal(new TurnRetryScheduled(result.TurnId, 1, 2, 741, ErrorClass.Transient, ErrorCodes.ProviderStreamTruncated.Value), Assert.Single(events.OfType<TurnRetryScheduled>()));
        Assert.Equal([Partial, "retry 2", "Done."], observer.Stream);
    }

    [Fact]
    public async Task A_stream_that_ends_early_on_every_attempt_says_so_and_not_that_the_provider_reported_an_error()
    {
        // The live campaign of 2026-12-04: a stream cut by a clean end showed "The model provider reported an error instead of an answer."
        IReadOnlyList<ModelEvent> cut = [new TextDelta(Partial), Truncated];
        await using KernelBench bench = await KernelBench.CreateAsync(cut, cut, cut, cut);
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 741);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 319);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 1_114);
        TurnResult result = await turn;

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderStreamTruncated.Value), (result.Outcome, result.Error?.Value));
        Assert.StartsWith("The model's answer stopped before its end", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(4, bench.Model.Requests.Count);
    }

    [Theory]
    [InlineData(ErrorClass.External, "AG1-PRV-020")]
    [InlineData(ErrorClass.Policy, "AG1-PRV-008")]
    [InlineData(ErrorClass.Validation, "AG1-PRV-016")]
    public async Task A_failure_of_another_class_is_not_retried(ErrorClass errorClass, string code)
    {
        await using KernelBench bench = await KernelBench.CreateAsync([new Error(errorClass, code)]);
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await WithoutWaitAsync(clock, session, session.PromptAsync("go", Ct));

        Assert.Equal((TurnOutcome.Failed, code), (result.Outcome, result.Error?.Value));
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<TurnRetryScheduled>());
        Assert.Single(bench.Model.Requests);
        Assert.Empty(clock.Set);
    }

    [Fact]
    public async Task A_retry_after_replaces_the_computed_delay_and_draws_no_jitter()
    {
        await using KernelBench bench = await KernelBench.CreateAsync([new Error(ErrorClass.Transient, Busy, 5_000)], Refused, ModelScript.Say("Done."));
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 5_000);
        await WaitThenAdvanceAsync(bench, clock, session, turn, 1_483);
        TurnResult result = await turn;

        // Seed 42's first draw (741 ms for attempt 1) is not taken by the wait the provider asked for; the second retry
        // draws it, against attempt 2's ceiling of 2 s: 1,483 ms.
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal([5_000, 1_483], (await bench.EventsAsync(session.SessionId)).OfType<TurnRetryScheduled>().Select(static retry => retry.DelayMs));
    }

    [Fact]
    public async Task A_retry_after_beyond_three_hundred_seconds_fails_at_once()
    {
        await using KernelBench bench = await KernelBench.CreateAsync([new Error(ErrorClass.Transient, Busy, 300_001)], ModelScript.Say("never"));
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await WithoutWaitAsync(clock, session, session.PromptAsync("go", Ct));

        Assert.Equal((TurnOutcome.Failed, Busy), (result.Outcome, result.Error?.Value));
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<TurnRetryScheduled>());
        Assert.Single(bench.Model.Requests);
        Assert.Empty(clock.Set);
    }

    [Fact]
    public async Task Cancelling_during_a_wait_ends_the_turn_without_the_clock_moving_and_nothing_is_sent_again()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Refused, ModelScript.Say("never"), ModelScript.Say("Still here."));
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();
        DateTimeOffset before = clock.GetUtcNow();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        Assert.Equal(TimeSpan.FromMilliseconds(741), await clock.NextOrNoneAsync(turn));
        session.CancelTurn();
        TurnResult result = await turn;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.Cancelled, before), (result.Outcome, clock.GetUtcNow()));
        Assert.Single(bench.Model.Requests);
        Assert.Equal(new TurnEnded(result.TurnId, TurnOutcome.Cancelled), events[^1]);
        Assert.Equal(TurnOutcome.EndTurn, (await session.PromptAsync("are you there?", Ct)).Outcome);
    }

    private static TimerWatch Watch(KernelBench bench)
    {
        var clock = new TimerWatch(bench.Journal.Clock);
        bench.Time = clock;
        return clock;
    }

    /// <summary>
    /// The next wait the turn sets must be the retry's wait of <paramref name="ms"/>; then it is let pass. A turn that sets
    /// another wait is cancelled and fails the test, and one that ends without a wait fails it, both at once.
    /// </summary>
    private static async Task WaitThenAdvanceAsync(KernelBench bench, TimerWatch clock, SessionActor session, Task<TurnResult> turn, int ms)
    {
        TimeSpan? due = await clock.NextOrNoneAsync(turn);
        if (due != TimeSpan.FromMilliseconds(ms))
        {
            session.CancelTurn();
            TurnResult ended = await turn;
            Assert.Fail($"The turn was to wait {ms} ms; it waited {due?.TotalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "not at all"} and ended {ended.Outcome}.");
        }

        bench.Journal.Clock.Advance(TimeSpan.FromMilliseconds(ms));
    }

    /// <summary>The turn's result; a turn that waits instead is cancelled and fails the test at once.</summary>
    private static async Task<TurnResult> WithoutWaitAsync(TimerWatch clock, SessionActor session, Task<TurnResult> turn)
    {
        if (await clock.NextOrNoneAsync(turn) is { } due)
        {
            session.CancelTurn();
            await turn;
            Assert.Fail($"The turn was not to wait; it waited {due.TotalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} ms.");
        }

        return await turn;
    }
}
