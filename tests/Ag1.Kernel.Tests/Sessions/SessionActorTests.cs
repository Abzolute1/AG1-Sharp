using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Sessions;

/// <summary>
/// Design spec §7.1 CO-2, CO-4: a session is one actor; what is asked of it happens in the order it was
/// asked, one thing at a time, and its state is what its events say.
/// </summary>
public sealed class SessionActorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_prompts_sent_together_run_one_after_the_other()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("One."), ModelScript.Say("Two."));
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> first = session.PromptAsync("first", Ct);
        Task<TurnResult> second = session.PromptAsync("second", Ct);
        TurnResult[] results = await Task.WhenAll(first, second);

        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        Assert.Equal(["One.", "Two."], results.Select(static result => result.FinalText), StringComparer.Ordinal);
        Assert.Equal(
            [EventTypes.TurnStarted, EventTypes.TurnEnded, EventTypes.TurnStarted, EventTypes.TurnEnded],
            types.Where(static type => type is EventTypes.TurnStarted or EventTypes.TurnEnded),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_session_describes_itself_from_its_events()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("One."));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("first", Ct);

        SessionSummary summary = await session.DescribeAsync();

        Assert.Equal((session.SessionId, SessionState.Active, false, 1, PolicyDocument.Default.Revision), (summary.SessionId, summary.State, summary.Tainted, summary.Turns, summary.PolicyRevision));
        Assert.Equal((await bench.EventsAsync(session.SessionId)).OfType<SessionCreated>().Single().WorkspaceId, summary.WorkspaceId);
    }

    [Fact]
    public async Task A_closed_session_takes_no_prompt()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Never."));
        SessionActor session = await bench.StartSessionAsync();

        await session.CloseAsync();
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => session.PromptAsync("go", Ct));

        Assert.Equal(ErrorCodes.SessionNotActive, refused.Code);
        Assert.Equal(SessionState.Closed, (await session.DescribeAsync()).State);
    }

    [Fact]
    public async Task Opening_a_session_the_journal_does_not_have_fails()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();

        JournalException missing = await Assert.ThrowsAsync<JournalException>(() => bench.OpenSessionAsync(SessionId.New(bench.Journal.Ids)));

        Assert.Equal(ErrorCodes.EntityNotFound, missing.Code);
    }

    [Fact]
    public async Task A_second_actor_for_the_same_session_sees_what_the_first_wrote()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("One."), ModelScript.Say("Two."));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("first", Ct);

        SessionActor other = await bench.OpenSessionAsync(session.SessionId);
        TurnResult result = await other.PromptAsync("second", Ct);

        Assert.Equal("Two.", result.FinalText);
        Assert.Equal(2, (await other.DescribeAsync()).Turns);
        // The first prompt, the tail it was answered after (audit 2026-12-02, V1), the answer, the second prompt and the live tail.
        Assert.Equal(5, bench.Model.Requests[1].Messages.Count);
    }

    [Fact]
    public async Task What_is_still_queued_when_the_actor_stops_ends_as_cancelled()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Never."));
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.ModelOverride = new HangingModel(bench.Model, asked);
        SessionActor session = await bench.StartSessionAsync();
        Task<TurnResult> running = session.PromptAsync("first", Ct);
        await asked.Task.WaitAsync(Ct);
        Task<TurnResult> queued = session.PromptAsync("second", Ct);

        await session.DisposeAsync();
        await session.DisposeAsync();

        // The turn that ran is journaled as cancelled; the prompt that waited behind it started none.
        Assert.Equal(TurnOutcome.Cancelled, (await running).Outcome);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<TurnStarted>());
        Assert.Equal(TurnOutcome.Cancelled, events.OfType<TurnEnded>().Single().Outcome);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.PromptAsync("third", Ct));
    }
}
