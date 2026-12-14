using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Retry;

/// <summary>
/// A model server on this PC that is not listening, as while it restarts and loads its model (the second live campaign of 2026-12-04,
/// row D-P8-74): the request is sent again every two seconds for up to five minutes, with the running line saying so, and spends none of
/// the retry policy's attempts, since nothing left; a cancel ends the wait at once; a server elsewhere is retried by the policy alone. And
/// how far the server has read the prompt is shown on the running line and never stored.
/// </summary>
public sealed class ServerAwayTests
{
    private static readonly IReadOnlyList<ModelEvent> Down = [new Error(ErrorClass.Transient, ErrorCodes.ProviderConnectFailed.Value, Message: "No connection to 127.0.0.1:8080 came about.")];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_server_on_this_pc_that_is_not_listening_is_waited_for_without_spending_the_attempts_and_its_answer_stands()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Down, Down, Down, Down, Down, ModelScript.Say("Done."));
        var observer = new RecordingObserver();
        bench.Observer = observer;
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<Ag1.Kernel.Turns.TurnResult> turn = session.PromptAsync("go", Ct);
        for (int wait = 0; wait < 5; wait++)
        {
            await PassAsync(bench, clock, session, turn, ModelExchange.ServerPoll);
        }

        Ag1.Kernel.Turns.TurnResult result = await turn;
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal((TurnOutcome.EndTurn, "Done.", 1), (result.Outcome, result.FinalText, result.Requests));
        Assert.Empty(events.OfType<TurnRetryScheduled>());
        Assert.Empty(events.OfType<TurnResponseDiscarded>());
        Assert.Equal(6, bench.Model.Requests.Count);
        Assert.Equal(5, observer.Live.Count(static line => string.Equals(line, "server away", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_server_on_this_pc_that_stays_away_for_five_minutes_fails_the_turn_in_one_plain_sentence()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Down, Down, ModelScript.Say("never"));
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<Ag1.Kernel.Turns.TurnResult> turn = session.PromptAsync("go", Ct);
        Assert.Equal(ModelExchange.ServerPoll, await clock.NextOrNoneAsync(turn));
        bench.Journal.Clock.Advance(ModelExchange.ServerWaitLimit);
        Ag1.Kernel.Turns.TurnResult result = await turn;

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderConnectFailed.Value), (result.Outcome, result.Error?.Value));
        Assert.Equal("The model server on this PC (http://127.0.0.1:8080) has not been ready for 5 minutes. Start it again, then send the message again.", result.ErrorMessage);
        Assert.Equal(2, bench.Model.Requests.Count);
    }

    [Fact]
    public async Task A_server_on_this_pc_that_answers_it_is_still_loading_its_model_is_waited_for_as_one_that_is_not_listening()
    {
        IReadOnlyList<ModelEvent> loading = [new Error(ErrorClass.Transient, ErrorCodes.ProviderLoading.Value, Message: "Loading model")];
        await using KernelBench bench = await KernelBench.CreateAsync(Down, loading, loading, ModelScript.Say("Done."));
        var observer = new RecordingObserver();
        bench.Observer = observer;
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<Ag1.Kernel.Turns.TurnResult> turn = session.PromptAsync("go", Ct);
        for (int wait = 0; wait < 3; wait++)
        {
            await PassAsync(bench, clock, session, turn, ModelExchange.ServerPoll);
        }

        Ag1.Kernel.Turns.TurnResult result = await turn;
        Assert.Equal((TurnOutcome.EndTurn, "Done."), (result.Outcome, result.FinalText));
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<TurnRetryScheduled>());
        Assert.Equal(3, observer.Live.Count(static line => string.Equals(line, "server away", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Cancelling_while_the_server_is_waited_for_ends_the_turn_at_once_and_nothing_is_sent_again()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Down, ModelScript.Say("never"), ModelScript.Say("Still here."));
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();
        DateTimeOffset before = clock.GetUtcNow();

        Task<Ag1.Kernel.Turns.TurnResult> turn = session.PromptAsync("go", Ct);
        Assert.Equal(ModelExchange.ServerPoll, await clock.NextOrNoneAsync(turn));
        session.CancelTurn();
        Ag1.Kernel.Turns.TurnResult result = await turn;

        Assert.Equal((TurnOutcome.Cancelled, before), (result.Outcome, clock.GetUtcNow()));
        Assert.Single(bench.Model.Requests);
        Assert.Equal(TurnOutcome.EndTurn, (await session.PromptAsync("are you there?", Ct)).Outcome);
    }

    [Fact]
    public async Task A_server_elsewhere_that_cannot_be_reached_is_retried_by_the_policy_alone()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(Down, Down, Down, Down);
        bench.Options = bench.Options with { Provider = Ag1.Domain.Providers.ProviderProfile.LocalDefault with { BaseUrl = new Uri("http://192.168.1.20:8080") } };
        TimerWatch clock = Watch(bench);
        SessionActor session = await bench.StartSessionAsync();

        Task<Ag1.Kernel.Turns.TurnResult> turn = session.PromptAsync("go", Ct);
        foreach (int ms in (int[])[741, 319, 1_114])
        {
            await PassAsync(bench, clock, session, turn, TimeSpan.FromMilliseconds(ms));
        }

        Ag1.Kernel.Turns.TurnResult result = await turn;
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderConnectFailed.Value), (result.Outcome, result.Error?.Value));
        Assert.Equal([2, 3, 4], (await bench.EventsAsync(session.SessionId)).OfType<TurnRetryScheduled>().Select(static retry => retry.Attempt));
    }

    [Fact]
    public async Task How_far_the_server_has_read_the_prompt_is_shown_on_the_running_line_and_never_stored()
    {
        IReadOnlyList<ModelEvent> answer = [new PromptProgress(2_048, 4_096, 0), new PromptProgress(4_096, 4_096, 0), new TextDelta("Done."), new Stop(StopReason.EndTurn)];
        await using KernelBench bench = await KernelBench.CreateAsync(answer);
        var observer = new RecordingObserver();
        bench.Observer = observer;
        SessionActor session = await bench.StartSessionAsync();

        Ag1.Kernel.Turns.TurnResult result = await session.PromptAsync("go", Ct);

        Assert.Equal((TurnOutcome.EndTurn, "Done."), (result.Outcome, result.FinalText));
        Assert.Equal(["waiting", "reading 2048 of 4096", "reading 4096 of 4096"], observer.Live);
        TurnModelResponded responded = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<TurnModelResponded>());
        await using Stream stored = await bench.Ports.Blobs.OpenReadAsync(responded.Response, Ct);
        using var bytes = new MemoryStream();
        await stored.CopyToAsync(bytes, Ct);
        Assert.DoesNotContain(ModelCodec.DecodeEvents(bytes.ToArray()), static one => one is PromptProgress);
    }

    private static TimerWatch Watch(KernelBench bench)
    {
        var clock = new TimerWatch(bench.Journal.Clock);
        bench.Time = clock;
        return clock;
    }

    /// <summary>The next wait the turn sets must be <paramref name="due"/>; then it is let pass. Another wait, or none, fails the test at once.</summary>
    private static async Task PassAsync(KernelBench bench, TimerWatch clock, SessionActor session, Task<Ag1.Kernel.Turns.TurnResult> turn, TimeSpan due)
    {
        TimeSpan? set = await clock.NextOrNoneAsync(turn);
        if (set != due)
        {
            session.CancelTurn();
            Ag1.Kernel.Turns.TurnResult ended = await turn;
            Assert.Fail($"The turn was to wait {due}; it waited {set?.ToString() ?? "not at all"} and ended {ended.Outcome}.");
        }

        bench.Journal.Clock.Advance(due);
    }
}
