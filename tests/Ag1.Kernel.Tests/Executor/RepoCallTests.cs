using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// <c>repo</c> in the Kernel (design spec P4.4 contract 17; plan revision 49, E2): <c>git.exe</c> is pinned from the
/// toolchain grants at the session's first <c>repo</c> call, and the call runs in T1 with the start of git's output in
/// its result; without a pinned git it is refused before anything runs.
/// </summary>
public sealed class RepoCallTests
{
    private const string Status = """{"action":"status","exitCode":0,"head":"## main\n M notes.txt\n","outputBytes":21,"outputSha256":"00","timedOut":false,"outputLimit":false}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_call_pins_git_and_each_call_runs_read_only_with_the_start_of_the_output()
    {
        var model = new ReactiveModel(_ => Call("repo", """{"action":"status"}"""), _ => Call("repo", """{"action":"log","max":3}"""), _ => ModelScript.Say("Read."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Toolchain["git.exe"] = ScriptedToolHost.Pinned("program:git.exe", "C:/toolchains/git.exe");
        bench.Tools.On("repo", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, Status)));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("what changed?", Ct);

        Assert.Equal(["git.exe"], bench.Tools.PinRequests);
        Assert.Equal(2, bench.Tools.ToolCalls.Count(static call => call is { Tool: "repo", Tier: Domain.Containment.ContainmentTier.ReadOnly }));
        Assert.Contains("git status: exit code 0", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains(" M notes.txt", Result(model, 1), StringComparison.Ordinal);
        Assert.Empty(bench.Presenter.Shown);
    }

    [Fact]
    public async Task Without_git_in_a_granted_toolchain_the_call_is_refused_before_anything_runs()
    {
        var model = new ReactiveModel(_ => Call("repo", """{"action":"status"}"""), _ => ModelScript.Say("No git."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("what changed?", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OpProposed refused = Assert.Single(events.OfType<OpProposed>(), static proposed => string.Equals(proposed.Kind, "repo.refused", StringComparison.Ordinal));
        Assert.Equal(ErrorCodes.VerifierUnavailable.Value, Assert.Single(events.OfType<OpFailed>(), failed => failed.OperationId == refused.OperationId).ErrorCode);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => string.Equals(call.Tool, "repo", StringComparison.Ordinal));
        Assert.Contains("git.exe, which is in no toolchain granted to this session", Result(model, 1), StringComparison.Ordinal);
        Assert.Equal(BudgetLedgerClass(), Kernel.Goals.BudgetLedger.ClassOf("repo"));
    }

    private static Contracts.Events.BudgetClass BudgetLedgerClass() => Contracts.Events.BudgetClass.Verification;
}
