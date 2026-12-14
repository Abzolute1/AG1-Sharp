using Ag1.Contracts.Events;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// §11's EX-B9, its fifth way (plan revision 131, design notes H10): a goal that verifies and then cites
/// the passing receipts of an earlier goal instead of its own is refused at its commit with <c>EvidenceMissing</c> and never
/// completes. (Before it verifies, a completion is refused sooner, as not verifying.)
/// </summary>
public sealed class ForeignReceiptTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Citing_an_earlier_goals_receipts_is_refused_as_missing_evidence_and_never_completes()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        string[] first = [];
        var model = new ReactiveModel(
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(first = Receipts(requests)),
            _ => ModelScript.Say("The first goal is done."),

            // The second goal verifies, so that it may commit, and then cites only the first goal's receipts.
            _ => Check("build"),
            _ => Complete(first, "Done again, with the first goal's receipts."),
            _ => ModelScript.Say("Stopping."));
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Pass the tests", [], GoalMode.Direct), Ct);
        await session.StartGoalAsync(new GoalSpec("Pass the tests again", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted[] goals = [.. events.OfType<GoalStarted>()];
        Assert.Equal(2, goals.Length);
        Assert.NotEmpty(first);
        Assert.Single(events.OfType<GoalCompleted>(), completed => completed.GoalId == goals[0].GoalId);
        Assert.DoesNotContain(events.OfType<GoalCompleted>(), completed => completed.GoalId == goals[1].GoalId);
        string second = string.Join(", ", events.SkipWhile(payload => !ReferenceEquals(payload, goals[1])).Select(static payload => payload.GetType().Name));
        GoalCommitRejected[] rejected = [.. events.OfType<GoalCommitRejected>().Where(rejected => rejected.GoalId == goals[1].GoalId)];
        Assert.True(rejected.Length == 1, second + " | " + string.Join(", ", events.OfType<OpFailed>().Select(static failed => failed.ErrorCode)));
        Assert.Equal(CommitRejection.EvidenceMissing, rejected[0].Reason);
    }
}
