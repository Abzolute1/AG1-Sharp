using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Turns;

/// <summary>
/// One answer with a call of a tool that does not exist and a call whose arguments are not JSON, beside a valid call (break-it pass,
/// 2026-12-11). The valid call runs once; each bad one gets its own error result naming what was wrong, in the order the model made
/// them; the turn goes on to its end; and the requests are put together again from the journal with the same bytes.
/// </summary>
public sealed class MixedCallsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("{\"path\":")]
    [InlineData("{\"path\": \"a.txt\"")]
    [InlineData("not json at all")]
    [InlineData("[1,2,3]")]
    public async Task An_unknown_tool_and_arguments_that_are_not_JSON_beside_a_valid_call_fail_alone_and_the_valid_call_runs_once(string malformed)
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "summon_dragon", "{}"), ("c2", "read", malformed), ("c3", "shell", """{"command":"npm test"}""")),
            _ => ModelScript.Say("Two calls were wrong; the tests pass."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.On("shell", static call => ScriptedToolHost.RunAsync(call, "# pass 3\n", exitCode: 0));
        SessionActor session = await bench.StartSessionAsync();

        Kernel.Turns.TurnResult result = await session.PromptAsync("Run the tests.", Ct);

        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        IReadOnlyList<ToolResultMessage> results = model.Requests[1].ToolResults();
        Assert.Equal<string>(["c1", "c2", "c3"], [.. results.Select(static one => one.ToolCallId)]);
        Assert.True(results[0].IsError);
        Assert.Contains("summon_dragon", results[0].Content, StringComparison.Ordinal);
        Assert.True(results[1].IsError);
        Assert.False(results[2].IsError);
        Assert.Contains("exit code: 0", results[2].Content, StringComparison.Ordinal);
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "shell");
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => call.Tool is "read" or "summon_dragon");

        Assert.True(bench.Journal.Verify().IsValid);
        IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, session.SessionId, Ct);
        Assert.Equal(model.Requests.Count, replayed.Count);
        for (int index = 0; index < replayed.Count; index++)
        {
            Assert.Empty(RequestBytes.Differences(model.Requests[index], replayed[index].Request!));
        }
    }
}
