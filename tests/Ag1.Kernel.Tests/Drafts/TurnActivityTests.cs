using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Drafts;

/// <summary>
/// The running line's notices in a turn (D-P8-65): each attempt of a request first says the model was asked; a transient failure's retry
/// comes between two attempts, which withdraws what the failed one told; the call the model writes is named with its target; and none of
/// it is journaled.
/// </summary>
public sealed class TurnActivityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_attempt_says_the_model_was_asked_a_retry_comes_between_two_and_the_call_written_is_named()
    {
        IReadOnlyList<ModelEvent> refused = [new Error(ErrorClass.Transient, "AG1-PRV-017")];
        await using KernelBench bench = await KernelBench.CreateAsync(
            refused,
            ModelScript.Call(("t1", "write", """{"path":"notes.txt","content":"Plan."}""")),
            ModelScript.Say("Done."));
        var observer = new RecordingObserver();
        bench.Observer = observer;
        var clock = new TimerWatch(bench.Journal.Clock);
        bench.Time = clock;
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        Assert.Equal(TimeSpan.FromMilliseconds(741), await clock.NextOrNoneAsync(turn));
        bench.Journal.Clock.Advance(TimeSpan.FromMilliseconds(741));
        TurnResult result = await turn;

        Assert.Equal((TurnOutcome.EndTurn, "Done."), (result.Outcome, result.FinalText));

        // The call's two halves: the first holds the whole path and is told at once; the end tells the size the second added.
        Assert.Equal(["waiting", "retry 2", "waiting", "drafting write notes.txt", "drafting write notes.txt", "waiting"], observer.Live);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.DoesNotContain(events, static payload => payload.GetType().Name.Contains("Activity", StringComparison.Ordinal));
    }
}
