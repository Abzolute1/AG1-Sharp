using System.Text;
using System.Text.Json.Nodes;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// Standard begins shell work contained and offers a recognised sandbox block once, only after it confirms that the
/// owner's normal PATH has a missing program. Full access starts normal shell work once with that non-elevated user
/// token instead, including ordinary file work and an absolute installed-tool launcher.
/// </summary>
public sealed class FullRightsOfferTests
{
    private const string Shell = """{"command":"npm test 2>&1 | tail -40"}""";
    private const string OwnerFileEdit = """{"command":"Set-Content -LiteralPath 'full-access.txt' -Value 'done'"}""";
    private const string Ghidra = """{"command":"& 'C:\\Users\\you\\Tools\\Ghidra\\ghidra_12.2_PUBLIC_20261016\\ghidraRun.bat' 'C:\\Users\\you\\Documents\\Example\\sample.bin'"}""";
    private const string TailNote = "'tail' is a Unix command, and Windows has no program by that name: in PowerShell for tail -n N use Select-Object -Last N.";
    private const string ItemNote = "In this sandbox Remove-Item, Rename-Item and Move-Item refuse a relative path with a bare \"Access is denied\".";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task In_standard_a_program_the_users_path_does_not_have_is_not_offered_and_the_model_reads_the_powershell_way()
    {
        var asked = new List<string>();
        await using KernelBench bench = await BenchAsync(Contained(TailNote, "program", ["tail"]), SessionMode.Standard);
        bench.FullRightsFinds = (name, _) =>
        {
            asked.Add(name);
            return ValueTask.FromResult(false);
        };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("test", Ct);

        Assert.Equal(["tail"], asked);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal([ContainmentTier.Write], bench.Tools.ToolCalls.Select(static call => call.Tier));
        string told = Told(bench);
        Assert.Contains("note: " + TailNote, told, StringComparison.Ordinal);
        Assert.DoesNotContain("full rights", told, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_standard_a_program_is_not_offered_when_one_it_lacked_is_not_found_or_there_is_no_way_to_look()
    {
        await using KernelBench partly = await BenchAsync(Contained("x", "program", ["node", "tail"]), SessionMode.Standard);
        partly.FullRightsFinds = static (name, _) => ValueTask.FromResult(string.Equals(name, "node", StringComparison.Ordinal));
        SessionActor first = await partly.StartSessionAsync();
        await first.PromptAsync("test", Ct);
        Assert.Equal([ContainmentTier.Write], partly.Tools.ToolCalls.Select(static call => call.Tier));

        await using KernelBench blind = await BenchAsync(Contained("x", "program", ["node"]), SessionMode.Standard);
        SessionActor second = await blind.StartSessionAsync();
        await second.PromptAsync("test", Ct);
        Assert.Equal([ContainmentTier.Write], blind.Tools.ToolCalls.Select(static call => call.Tier));

        // A receipt that names no program, as one written before 2026-12-11, is not offered either.
        await using KernelBench older = await BenchAsync(Contained("x", "program", null), SessionMode.Standard);
        older.FullRightsFinds = static (_, _) => ValueTask.FromResult(true);
        SessionActor third = await older.StartSessionAsync();
        await third.PromptAsync("test", Ct);
        Assert.Equal([ContainmentTier.Write], older.Tools.ToolCalls.Select(static call => call.Tier));

        // Nor one that names more than the tool host keeps: nothing of it is looked for.
        var asked = new List<string>();
        await using KernelBench many = await BenchAsync(Contained("x", "program", [.. Enumerable.Range(0, 9).Select(static i => $"p{i}")]), SessionMode.Standard);
        many.FullRightsFinds = (name, _) =>
        {
            asked.Add(name);
            return ValueTask.FromResult(true);
        };
        SessionActor fourth = await many.StartSessionAsync();
        await fourth.PromptAsync("test", Ct);
        Assert.Equal([ContainmentTier.Write], many.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Empty(asked);
    }

    [Fact]
    public async Task A_program_the_users_path_has_is_still_offered_and_the_approver_reads_its_name()
    {
        await using KernelBench bench = await BenchAsync(Contained("'rg' is not a program in this sandbox (no folder on its PATH has it).", "program", ["rg"]), SessionMode.Standard);
        bench.FullRightsFinds = static (name, _) => ValueTask.FromResult(string.Equals(name, "rg", StringComparison.Ordinal));
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("search", Ct);

        ApprovalView view = Assert.Single(bench.Presenter.Shown);
        Assert.Equal(("shell", ContainmentTier.HostControl, AskReason.FullRights), (view.Tool, view.Tier, Assert.Single(view.Reasons)));
        Assert.Equal(("Why", "The sandbox stopped it: it runs rg, which the sandbox cannot find but your own PATH has."), (view.Fields[1].Label, view.Fields[1].Value));
        Assert.Equal([ContainmentTier.Write, ContainmentTier.HostControl], bench.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Contains("note: the sandbox blocked this command, so it ran again with the user's full rights", Told(bench), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_standard_an_item_cmdlets_refusal_that_failed_the_command_is_not_offered_and_the_model_reads_the_full_path_way()
    {
        await using KernelBench bench = await BenchAsync(Contained(ItemNote, blocked: null, missing: null), SessionMode.Standard);
        bench.FullRightsFinds = static (_, _) => ValueTask.FromResult(true);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("clean up", Ct);

        Assert.Equal([ContainmentTier.Write], bench.Tools.ToolCalls.Select(static call => call.Tier));
        string told = Told(bench);
        Assert.Contains("exit code: 1", told, StringComparison.Ordinal);
        Assert.Contains("note: " + ItemNote, told, StringComparison.Ordinal);
        Assert.DoesNotContain("full rights", told, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pipe", "The sandbox stopped it: it needs a named pipe, which no sandbox can create (dotnet test, parallel builds, Python workers, Node child processes).")]
    [InlineData("folders", "The sandbox stopped it: it needs to inspect a folder outside this session's workspace (for example, folders above it, git init or some Node tools).")]
    [InlineData("network", "The sandbox stopped it: it needs the network, which the sandbox does not have (a restore, an install, a fetch or push).")]
    public async Task The_other_kinds_are_offered_as_before_with_their_reason(string blocked, string why)
    {
        await using KernelBench bench = await BenchAsync(Contained("x", blocked, null), SessionMode.Standard);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("build", Ct);

        ApprovalView view = Assert.Single(bench.Presenter.Shown);
        Assert.Equal((AskReason.FullRights, why), (Assert.Single(view.Reasons), view.Fields[1].Value));
        Assert.Equal([ContainmentTier.Write, ContainmentTier.HostControl], bench.Tools.ToolCalls.Select(static call => call.Tier));
    }

    [Fact]
    public async Task In_full_access_an_ordinary_file_edit_starts_once_with_the_owners_non_elevated_rights()
    {
        await using KernelBench bench = await BenchWithAsync(OwnerFileEdit, SessionMode.FullAccess);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Edit the file", Ct);

        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal([ContainmentTier.HostControl], bench.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Contains("ran outside", Told(bench), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_full_access_an_installed_tool_from_an_absolute_path_starts_without_a_sandbox_attempt()
    {
        await using KernelBench bench = await BenchWithAsync(Ghidra, SessionMode.FullAccess);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Open the sample in Ghidra", Ct);

        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal([ContainmentTier.HostControl], bench.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Contains("ran outside", Told(bench), StringComparison.Ordinal);
    }

    private static async Task<KernelBench> BenchAsync(string contained, SessionMode mode)
    {
        KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("Done."));
        return await ConfigureAsync(bench, mode, contained);
    }

    private static async Task<KernelBench> BenchWithAsync(string arguments, SessionMode mode)
    {
        KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", arguments)), ModelScript.Say("Done."));
        return await ConfigureAsync(bench, mode, Data(0, "the command's output", null, null, null));
    }

    private static async Task<KernelBench> ConfigureAsync(KernelBench bench, SessionMode mode, string contained)
    {
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [.. bench.Tools.Environment.Tiers.Union([ContainmentTier.HostControl])] };
        bench.Tools.On("shell", call => ValueTask.FromResult(call.Call.Tier == ContainmentTier.HostControl
            ? ScriptedToolHost.Succeeded(call, Data(0, "ran outside", null, null, null), EffectCertainty.Committed)
            : ScriptedToolHost.Succeeded(call, contained, EffectCertainty.Committed)));
        await bench.SetModeAsync(mode);
        return bench;
    }

    private static string Contained(string note, string? blocked, string[]? missing) => Data(1, "the command's output", note, blocked, missing);

    private static string Data(int exitCode, string tail, string? note, string? blocked, string[]? missing)
    {
        var data = new JsonObject
        {
            ["shell"] = "powershell",
            ["exitCode"] = exitCode,
            ["timedOut"] = false,
            ["outputLimit"] = false,
            ["outputBytes"] = tail.Length,
            ["outputSha256"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(tail))),
            ["tail"] = tail,
        };
        if (note is not null)
        {
            data["note"] = note;
        }

        if (blocked is not null)
        {
            data["blocked"] = blocked;
        }

        if (missing is not null)
        {
            data["missing"] = new JsonArray([.. missing.Select(static name => (JsonNode?)JsonValue.Create(name))]);
        }

        return data.ToJsonString();
    }

    /// <summary>What the model was told, in its last request, of the shell call.</summary>
    private static string Told(KernelBench bench) => bench.Model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;
}
