using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Cancellation;

/// <summary>
/// Design spec AC-3.13, the kernel's part: cancelling a turn while a command runs withdraws the command,
/// journals what is known about its effect, ends the turn as cancelled and leaves the session usable. (That the
/// command's processes end within two seconds is shown against the real tool host.)
/// </summary>
public sealed class TurnCancellationTests
{
    private const string Shell = """{"command":"ping -t localhost"}""";
    private const string Cancelled = "The action was cancelled. ";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cancelling_during_a_command_journals_the_cancellation_and_the_session_stays_usable()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "shell", Shell), ("c2", "read", """{"path":"notes.txt"}""")),
            ModelScript.Say("Still here."));
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Tools.Hang("shell", running);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await CallStarted.WaitAsync(running, turn, Ct);
        session.CancelTurn();
        TurnResult result = await turn;

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = events.OfType<OpStarted>().Single().OperationId;
        Assert.Equal((TurnOutcome.Cancelled, 1), (result.Outcome, result.Requests));
        Assert.Equal(new OpCancelled(operation, EffectCertainty.Unknown), events.OfType<OpCancelled>().Single());
        Assert.Equal(new TurnEnded(result.TurnId, TurnOutcome.Cancelled), events[^1]);
        Assert.Single(events.OfType<OpProposed>());

        // The session takes the next prompt, and the model sees what became of both calls.
        TurnResult next = await session.PromptAsync("are you there?", Ct);
        IReadOnlyList<ToolResultMessage> told = bench.Model.Requests[1].ToolResults();
        Assert.Equal((TurnOutcome.EndTurn, "Still here."), (next.Outcome, next.FinalText));
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolCancelled, Cancelled + "It is not known whether it had an effect; check before relying on it."), told[0].Content, StringComparison.Ordinal);
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolNotRun, "This call was not run: the turn ended before it was reached."), told[1].Content, StringComparison.Ordinal);
        Assert.Equal((SessionState.Active, 2), ((await session.DescribeAsync()).State, (await session.DescribeAsync()).Turns));
    }

    [Fact]
    public async Task A_cancelled_command_of_a_read_only_session_cannot_have_changed_anything()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("Still here."));
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await bench.SetModeAsync(SessionMode.ReadOnly);
        bench.Tools.Hang("shell", running);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("go", Ct);
        await CallStarted.WaitAsync(running, turn, Ct);
        session.CancelTurn();
        await turn;
        await session.PromptAsync("are you there?", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(EffectCertainty.None, events.OfType<OpCancelled>().Single().Effect);
        Assert.Equal(Domain.Containment.ContainmentTier.ReadOnly, bench.Tools.Calls.Single().Tier);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolCancelled, Cancelled + "Nothing was changed."), bench.Model.Requests[1].ToolResults().Single().Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_while_the_model_answers_ends_the_turn_without_an_answer()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Now I answer."));
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.ModelOverride = new HangingModel(bench.Model, asked);
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("first", Ct);
        await asked.Task.WaitAsync(Ct);
        session.CancelTurn();
        TurnResult result = await turn;

        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        Assert.Equal((TurnOutcome.Cancelled, 0, string.Empty), (result.Outcome, result.Requests, result.FinalText));
        Assert.Equal([EventTypes.SessionCreated, EventTypes.TurnStarted, EventTypes.ContextRecorded, EventTypes.ContextCompiled, EventTypes.TurnModelRequested, EventTypes.TurnEnded], types, StringComparer.Ordinal);

        TurnResult next = await session.PromptAsync("second", Ct);
        Assert.Equal((TurnOutcome.EndTurn, "Now I answer."), (next.Outcome, next.FinalText));
        Assert.Equal(["first", "second"], bench.Model.Requests[0].Messages.Take(2).Select(static message => ((UserMessage)message).Text), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Cancelling_when_no_turn_runs_does_nothing()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Fine."));
        SessionActor session = await bench.StartSessionAsync();

        session.CancelTurn();
        TurnResult result = await session.PromptAsync("go", Ct);
        session.CancelTurn();

        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
    }

    [Fact]
    public async Task A_prompt_whose_caller_gives_up_ends_as_cancelled_too()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)));
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Hang("shell", running);
        SessionActor session = await bench.StartSessionAsync();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        Task<TurnResult> turn = session.PromptAsync("go", caller.Token);
        await CallStarted.WaitAsync(running, turn, Ct);
        await caller.CancelAsync();

        Assert.Equal(TurnOutcome.Cancelled, (await turn).Outcome);
        Assert.Equal(EffectCertainty.Unknown, (await bench.EventsAsync(session.SessionId)).OfType<OpCancelled>().Single().Effect);
    }
}
