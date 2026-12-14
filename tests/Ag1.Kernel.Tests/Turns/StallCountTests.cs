using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// Which turns the stall count takes (design spec P4.4 contract 12; audit 2026-12-02 G10): only a turn that ended normally and
/// ran a tool call carries the goal's stall triple. A provider's failure, a cancellation, a cut-off answer or a reply with no call
/// says nothing about progress, and three of them never stall a goal.
/// </summary>
public sealed class StallCountTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Failed_turns_and_answers_without_a_call_carry_no_triple_and_never_stall_the_goal()
    {
        IReadOnlyList<ModelEvent> failure = [new Error(ErrorClass.External, "AG1-PRV-099")];
        var model = new ReactiveModel(
            _ => Call("ls", "{}"),
            _ => ModelScript.Say("Started."),
            _ => failure,
            _ => failure,
            _ => failure,
            _ => ModelScript.Say("What should I do next?"),
            _ => ModelScript.Say("Still waiting for you."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Ship it", [], GoalMode.Direct), Ct);
        TurnResult[] later = [await session.PromptAsync("go on", Ct), await session.PromptAsync("go on", Ct), await session.PromptAsync("go on", Ct), await session.PromptAsync("well?", Ct), await session.PromptAsync("well?", Ct)];

        Assert.Equal([TurnOutcome.Failed, TurnOutcome.Failed, TurnOutcome.Failed, TurnOutcome.EndTurn, TurnOutcome.EndTurn], later.Select(static turn => turn.Outcome));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<GoalStalled>());
        TurnEnded[] ends = [.. events.OfType<TurnEnded>()];
        Assert.NotNull(ends[0].Progress);
        Assert.All(ends[1..], static ended => Assert.Null(ended.SourceRevision ?? ended.VerificationStatus ?? ended.Progress));
    }
}
