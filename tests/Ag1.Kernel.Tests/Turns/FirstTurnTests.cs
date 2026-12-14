using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// Design spec P3.1: one scripted turn end to end in the kernel — a read, a command and a write that is asked
/// for, approved, consumed once and journaled.
/// </summary>
public sealed class FirstTurnTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_turn_reads_runs_a_command_and_writes_after_one_approval()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            ModelScript.Call(("c2", "shell", """{"command":"Get-ChildItem"}""")),
            ModelScript.Call(("c3", "write", """{"path":"summary.md","content":"# Summary\n","expectedSha256":"absent"}""")),
            ModelScript.Say("Done."));
        bench.Tools.Files["notes.txt"] = "alpha\n";
        bench.Presenter.Approve().Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Summarise the notes.", Ct);

        Assert.True(result.Error is null, $"the turn failed with {result.Error}: {string.Join(", ", await bench.TypesAsync(session.SessionId))}");
        Assert.Equal((TurnOutcome.EndTurn, 4, "Done.", false), (result.Outcome, result.Requests, result.FinalText, result.BlockedOnApproval));
        Assert.Equal("# Summary\n", bench.Tools.Files["summary.md"]);
        Assert.Equal(["read", "shell", "write", "write"], bench.Tools.ToolCalls.Select(static call => call.Tool), StringComparer.Ordinal);
        Assert.Equal(["shell", "write"], bench.Presenter.Shown.Select(static view => view.Tool), StringComparer.Ordinal);
        IReadOnlyList<string> types = await bench.TypesAsync(session.SessionId);
        Assert.Equal(1, KernelBench.Count(types, EventTypes.TurnStarted));
        Assert.Equal(4, KernelBench.Count(types, EventTypes.TurnModelResponded));
        Assert.Equal(4, FreshnessChecks.Without(await bench.EventsAsync(session.SessionId)).OfType<OpSucceeded>().Count());
        Assert.Equal(2, KernelBench.Count(types, EventTypes.ApprovalConsumed));
        Assert.Equal(EventTypes.TurnEnded, types[^1]);
        SessionSummary summary = await session.DescribeAsync();
        // The command could have read outside the workspace, so the session is tainted (revision 31, B-P3-02).
        Assert.Equal((SessionState.Active, true, 1), (summary.State, summary.Tainted, summary.Turns));
        Assert.Equal(4, bench.Model.Requests.Count);
        Assert.IsType<ToolResultMessage>(bench.Model.Requests[1].Messages[^2]);
    }
}
