using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// A call whose tool host could not be started inside its tier (2026-12-03): the launcher fails closed, so the call never left and
/// nothing ran. It settles as failed with nothing changed, not as interrupted with its effect unknown, and the model reads the
/// launcher's own words: for a sandbox Windows has no room for, that running it again cannot help and what the user can do. In
/// Standard a shell command is then offered with the user's full rights, as one the sandbox stopped is; Locked down only refuses.
/// </summary>
public sealed class SandboxRefusalTests
{
    private const string Shell = """{"command":"dotnet build"}""";
    private const string NoRoom = "The sandbox for this folder could not start, so nothing was run. Windows has no room left for new sandboxes until you sign out of Windows and back in, or restart it; running the command again before then will not help.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task In_locked_down_a_command_whose_sandbox_cannot_start_fails_with_nothing_changed_and_the_model_is_told_not_to_retry()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("I see."));
        NoRoomForTheSandbox(bench);
        bench.Presenter.Approve();
        await bench.SetModeAsync(SessionMode.Interactive);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = events.OfType<OpStarted>().Single().OperationId;
        OpFailed failed = events.OfType<OpFailed>().Single();
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal((operation, EffectCertainty.None, ErrorCodes.ContainmentNoRoomForNewSandbox.Value), (failed.OperationId, failed.Effect, failed.ErrorCode));
        Assert.Empty(events.OfType<OpInterrupted>());
        Assert.Equal([ContainmentTier.Write], bench.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Equal([AskReason.ModeRequiresApproval], bench.Presenter.Shown.SelectMany(static view => view.Reasons));
        string told = bench.Model.Requests[1].ToolResults().Single().Content;
        Assert.Contains("running the command again before then will not help", told, StringComparison.Ordinal);
        Assert.DoesNotContain("full rights", told, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_standard_a_command_whose_sandbox_cannot_start_is_offered_with_full_rights_and_says_why()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("Done."));
        NoRoomForTheSandbox(bench);
        bench.Presenter.Approve();
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("build", Ct);

        ApprovalView view = Assert.Single(bench.Presenter.Shown);
        Assert.Equal(("shell", ContainmentTier.HostControl, AskReason.FullRights), (view.Tool, view.Tier, Assert.Single(view.Reasons)));
        Assert.Contains("Windows has no room for new sandboxes until you sign out", view.Fields[1].Value, StringComparison.Ordinal);
        Assert.Equal([ContainmentTier.Write, ContainmentTier.HostControl], bench.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Contains(
            "note: the sandbox blocked this command, so it ran again with the user's full rights",
            bench.Model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SessionMode.Standard)]
    [InlineData(SessionMode.FullAccess)]
    public async Task A_download_runs_once_with_full_rights_and_only_standard_needs_an_approved_retry(SessionMode mode)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("Downloaded."));
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers.Union([ContainmentTier.HostControl])] };
        bench.Tools.On("shell", static call => call.Call.Tier == ContainmentTier.HostControl
            ? ValueTask.FromResult(ScriptedToolHost.Succeeded(call, ShellData("download succeeded"), EffectCertainty.Committed))
            : ValueTask.FromResult(NetworkPreflight()));
        if (mode == SessionMode.Standard)
        {
            bench.Presenter.Approve();
        }

        await bench.SetModeAsync(mode);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Download.", Ct);

        string told = bench.Model.Requests[^1].ToolResults().Single().Content;
        Assert.Contains("download succeeded", told, StringComparison.Ordinal);
        if (mode == SessionMode.FullAccess)
        {
            Assert.Empty(bench.Presenter.Shown);
            Assert.Equal(ContainmentTier.HostControl, Assert.Single(bench.Tools.ToolCalls).Tier);
            Assert.DoesNotContain("ran again", told, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(AskReason.FullRights, Assert.Single(Assert.Single(bench.Presenter.Shown).Reasons));
        Assert.Equal([ContainmentTier.Write, ContainmentTier.HostControl], bench.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Contains("note: the sandbox blocked this command, so it ran again with the user's full rights", told, StringComparison.Ordinal);

        // 2026-12-10: that a check gets no such run is said where the pass is read, above the output.
        Assert.Contains(
            "note: the sandbox blocked this command, so it ran again with the user's full rights; this is that run. What it shows holds outside the sandbox only: "
            + "check runs in the sandbox and is never run again, so a check that needs what was blocked fails.\n",
            told,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A command the tool host refuses as process control (AG1's own rule, not the sandbox's) is refused in every tier, so in Standard it
    /// ends with its refusal: the user is not asked to grant full rights to a command that can never run, and the model reads why.
    /// </summary>
    [Fact]
    public async Task In_standard_a_process_control_refusal_ends_the_call_and_is_not_offered_with_full_rights()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", """{"command":"Stop-Process -Name node"}""")), ModelScript.Say("I see."));
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers.Union([ContainmentTier.HostControl])] };
        bench.Tools.On("shell", static _ => ValueTask.FromResult(ProcessControlRefusal()));
        bench.Presenter.Approve();
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Stop node.", Ct);

        Assert.DoesNotContain(bench.Presenter.Shown, static view => view.Reasons.Contains(AskReason.FullRights));
        Assert.Equal([ContainmentTier.Write], bench.Tools.ToolCalls.Select(static call => call.Tier));
        string told = bench.Model.Requests[^1].ToolResults().Single().Content;
        Assert.Contains("AG1 does not run shell commands that stop or kill", told, StringComparison.Ordinal);
        Assert.DoesNotContain("full rights", told, StringComparison.Ordinal);
    }

    private static ToolHostResult ProcessControlRefusal()
    {
        const string message = "AG1 does not run shell commands that stop or kill operating-system processes, because their targets can reach outside this tool call; nothing was started.";
        using JsonDocument data = JsonDocument.Parse("""{"shell":"powershell","exitCode":null,"timedOut":false,"outputLimit":false,"outputBytes":0,"outputSha256":"e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855","tail":"","blocked":"process-control"}""");
        var failure = new ToolFailure(ErrorCodes.ProcessControlRefused.Value, ErrorCodes.ProcessControlRefused.Class, message);
        return ScriptedToolHost.Result(ToolStatus.Failed, new ToolReceipt("shell", EffectCertainty.None, failure, null, [], data.RootElement.Clone()));
    }

    /// <summary>The write tier's tool host cannot start, as when Windows' table of sandboxes is full; the user's own tier runs.</summary>
    private static void NoRoomForTheSandbox(KernelBench bench)
    {
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers.Union([ContainmentTier.HostControl])] };
        bench.Tools.On("shell", static call => call.Call.Tier == ContainmentTier.HostControl
            ? ValueTask.FromResult(ScriptedToolHost.Succeeded(call, ShellData("Build succeeded."), EffectCertainty.Committed))
            : throw new ContainmentException(ErrorCodes.ContainmentNoRoomForNewSandbox, NoRoom));
    }

    private static string ShellData(string tail)
    {
        string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(tail)));
        return $"{{\"shell\":\"powershell\",\"exitCode\":0,\"timedOut\":false,\"outputLimit\":false,\"outputBytes\":{tail.Length},\"outputSha256\":\"{digest}\",\"tail\":\"{tail}\"}}";
    }

    private static ToolHostResult NetworkPreflight()
    {
        const string message = "The contained shell is deliberately offline; nothing was started.";
        using JsonDocument data = JsonDocument.Parse("""{"shell":"powershell","exitCode":null,"timedOut":false,"outputLimit":false,"outputBytes":0,"outputSha256":"e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855","tail":"","blocked":"network"}""");
        var failure = new ToolFailure(ErrorCodes.ToolHostFailed.Value, ErrorCodes.ToolHostFailed.Class, message);
        return ScriptedToolHost.Result(ToolStatus.Failed, new ToolReceipt("shell", EffectCertainty.None, failure, null, [], data.RootElement.Clone()));
    }
}
