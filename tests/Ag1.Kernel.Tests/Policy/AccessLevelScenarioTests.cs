using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Approvals;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Policy;

/// <summary>
/// The three access levels in a running session (2026-12-03, <see cref="AccessLevels"/>): what each runs without a question,
/// what each asks, and a change of level in the middle of a session.
/// </summary>
public sealed class AccessLevelScenarioTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";
    private const string WriteAgain = """{"path":"two.txt","content":"two\n","expectedSha256":"absent"}""";
    private const string Shell = """{"command":"dotnet build"}""";
    private const string Fetch = """{"url":"https://example.com/page"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_chat_with_no_tool_call_runs_in_every_level_without_a_question()
    {
        foreach (SessionMode level in (SessionMode[])[SessionMode.Standard, SessionMode.FullAccess, SessionMode.Interactive])
        {
            await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Hello."));
            await bench.SetModeAsync(level);
            SessionActor session = await bench.StartSessionAsync();

            TurnResult result = await session.PromptAsync("Hi", Ct);

            Assert.Equal((TurnOutcome.EndTurn, "Hello."), (result.Outcome, result.FinalText));
            Assert.Empty(bench.Presenter.Shown);
            Assert.Empty(bench.Tools.ToolCalls);
        }
    }

    [Fact]
    public async Task In_standard_an_edit_in_the_opened_folder_and_a_contained_command_run_without_a_question()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Write), ("c2", "shell", Shell)), ModelScript.Say("Done."));
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("write it and build", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal("new\n", bench.Tools.Files["out.txt"]);
        Assert.All(events.OfType<OpAuthorized>(), static authorized => Assert.Equal(AuthorizationBasis.Policy, authorized.Basis));

        // The command ran contained, in the write tier, and nothing ran with the user's rights.
        Assert.Equal([ContainmentTier.Write], bench.Tools.ToolCalls.Where(static call => string.Equals(call.Tool, "shell", StringComparison.Ordinal)).Select(static call => call.Tier));
    }

    [Fact]
    public async Task In_standard_a_protected_file_asks_and_a_fetch_of_a_new_site_does_not()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "write", """{"path":".git/hooks/pre-commit","content":"x\n","expectedSha256":"absent"}"""), ("c2", "web_fetch", Fetch)),
            ModelScript.Say("Done."));
        bench.Tools.Environment = WithTiers(bench.Tools.Environment, ContainmentTier.WriteNet, ContainmentTier.HostControl);
        bench.Tools.On("web_fetch", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{}")));
        bench.Presenter.Deny();
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("set a hook and look something up", Ct);

        Assert.Equal([("write", AskReason.ProtectedPath)], bench.Presenter.Shown.Select(static view => (view.Tool, Assert.Single(view.Reasons))));
        Assert.False(bench.Tools.Files.ContainsKey(".git/hooks/pre-commit"));
        Assert.Single(bench.Tools.ToolCalls, static call => string.Equals(call.Tool, "web_fetch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task In_full_access_nothing_asks_and_a_command_starts_once_with_the_users_normal_rights()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "write", Write), ("c2", "shell", Shell), ("c3", "web_fetch", Fetch)),
            ModelScript.Say("Done."));
        Blocked(bench);
        bench.Tools.On("web_fetch", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{}")));
        await bench.SetModeAsync(SessionMode.FullAccess);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("do all of it", Ct);

        Assert.Empty(bench.Presenter.Shown);
        Assert.Equal("new\n", bench.Tools.Files["out.txt"]);
        Assert.Equal([ContainmentTier.HostControl], bench.Tools.ToolCalls.Where(static call => string.Equals(call.Tool, "shell", StringComparison.Ordinal)).Select(static call => call.Tier));
        Assert.Single(bench.Tools.ToolCalls, static call => string.Equals(call.Tool, "web_fetch", StringComparison.Ordinal));
        Assert.Contains("exit code: 0", ResultOf(bench, "shell"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_locked_down_every_change_and_command_asks_and_nothing_runs_with_full_rights()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "write", Write), ("c2", "shell", Shell), ("c3", "web_fetch", Fetch)),
            ModelScript.Say("Done."));
        Blocked(bench);
        bench.Presenter.Approve().Approve().Deny();
        await bench.SetModeAsync(SessionMode.Interactive);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("do all of it", Ct);

        Assert.Equal(
            [("write", AskReason.ModeRequiresApproval), ("shell", AskReason.ModeRequiresApproval), ("web_fetch", AskReason.TaintedEgress)],
            bench.Presenter.Shown.Select(static view => (view.Tool, Assert.Single(view.Reasons))));

        // The command the sandbox blocked stays blocked: Locked down never offers it the user's rights.
        Assert.Equal([ContainmentTier.Write], bench.Tools.ToolCalls.Where(static call => string.Equals(call.Tool, "shell", StringComparison.Ordinal)).Select(static call => call.Tier));
        Assert.DoesNotContain("full rights", ResultOf(bench, "shell"), StringComparison.Ordinal);
        Assert.Contains("named pipe", ResultOf(bench, "shell"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_standard_a_blocked_command_asks_once_to_run_with_full_rights_and_runs_after_a_yes()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("Done."));
        Blocked(bench);
        bench.Presenter.Approve();
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("build", Ct);

        ApprovalView view = Assert.Single(bench.Presenter.Shown);
        Assert.Equal(("shell", ContainmentTier.HostControl, AskReason.FullRights), (view.Tool, view.Tier, Assert.Single(view.Reasons)));
        Assert.Equal(["Runs as", "Why", "Command"], view.Fields.Take(3).Select(static field => field.Label), StringComparer.Ordinal);
        Assert.Contains("named pipe", view.Fields[1].Value, StringComparison.Ordinal);
        Assert.Equal([ContainmentTier.Write, ContainmentTier.HostControl], bench.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Contains("note: the sandbox blocked this command, so it ran again with the user's full rights", ResultOf(bench, "shell"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_standard_a_blocked_command_never_runs_outside_the_sandbox_when_nobody_can_approve()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("Blocked."));
        Blocked(bench);
        bench.Presenter.IsAttached = false;
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("build", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.True(result.BlockedOnApproval);
        Assert.Equal([ContainmentTier.Write], bench.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Empty(bench.Presenter.Shown);
        Assert.Empty(events.OfType<ApprovalRequested>());
        Assert.Empty(events.OfType<ApprovalConsumed>());
        Assert.Equal(nameof(DenyReason.Headless), Assert.Single(events.OfType<OpDenied>()).Reason);
    }

    [Fact]
    public async Task In_standard_a_no_to_full_rights_leaves_the_contained_result_with_one_line_that_says_so()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "shell", Shell)), ModelScript.Say("Done."));
        Blocked(bench);
        bench.Presenter.Deny();
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("build", Ct);

        string result = ResultOf(bench, "shell");
        Assert.Equal([ContainmentTier.Write], bench.Tools.ToolCalls.Select(static call => call.Tier));
        Assert.Contains("note: the sandbox blocked this command, and the user chose not to run it with full rights.", result, StringComparison.Ordinal);
        Assert.Contains("exit code: 1", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_standard_a_yes_for_the_session_lets_later_blocked_commands_run_with_full_rights_without_asking()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "shell", Shell)),
            ModelScript.Call(("c2", "shell", """{"command":"dotnet test"}""")),
            ModelScript.Say("Done."));
        Blocked(bench);
        bench.Presenter.Then(static (view, _) => ValueTask.FromResult(new ApprovalAnswer(view.ApprovalId, view.ActionDigest, ApprovalDecision.Approve, ScriptedApprovalPresenter.Displayed(view), ForSession: true)));
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("build and test", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(bench.Presenter.Shown);
        Assert.Equal(true, Assert.Single(events.OfType<ApprovalGranted>()).ForSession);
        Assert.Equal([ContainmentTier.Write, ContainmentTier.HostControl, ContainmentTier.Write, ContainmentTier.HostControl], bench.Tools.ToolCalls.Select(static call => call.Tier));
    }

    [Fact]
    public async Task A_level_changed_in_the_middle_of_a_turn_counts_from_the_next_action_and_is_journaled()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "write", Write)), ModelScript.Call(("c2", "write", WriteAgain)), ModelScript.Say("Done."));
        bench.Presenter.Deny();
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();
        bool changed = false;
        bench.Tools.BeforeExecute = async call =>
        {
            if (!changed && string.Equals(call.Tool, "write", StringComparison.Ordinal) && !KernelBench.IsPreview(call))
            {
                // The owner picks Locked down while the first write runs, as session.mode.set does from the Host.
                changed = true;
                await bench.AppendToSessionAsync(session.SessionId, new SessionModeChanged(SessionMode.Interactive));
            }
        };

        await session.PromptAsync("write two files", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal("new\n", bench.Tools.Files["out.txt"]);
        Assert.False(bench.Tools.Files.ContainsKey("two.txt"));
        Assert.Equal(("write", AskReason.ModeRequiresApproval), (Assert.Single(bench.Presenter.Shown).Tool, Assert.Single(bench.Presenter.Shown[0].Reasons)));
        Assert.Equal(SessionMode.Interactive, Assert.Single(events.OfType<SessionModeChanged>()).Mode);
        Assert.Equal(SessionMode.Interactive, (await bench.Reader.FindSessionAsync(session.SessionId, Ct))!.Mode);
    }

    [Fact]
    public async Task A_level_looser_than_the_default_is_refused_by_the_journal_without_the_owner_s_approval()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Hello."));
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        Domain.Errors.AuthorityException refused = await Assert.ThrowsAsync<Domain.Errors.AuthorityException>(() => bench.AppendToSessionAsync(session.SessionId, new SessionModeChanged(SessionMode.FullAccess)));
        await bench.AppendToSessionAsync(session.SessionId, new SessionModeChanged(SessionMode.Interactive));
        await bench.AppendToSessionAsync(session.SessionId, new SessionModeChanged(null));

        Assert.Equal(Domain.Errors.ErrorCodes.ActionDenied, refused.Code);
        Assert.Null((await bench.Reader.FindSessionAsync(session.SessionId, Ct))!.Mode);

        // Under a default of full access, Standard is stricter and needs nothing; the journal keeps it in its own column (schema 11).
        await bench.SetModeAsync(SessionMode.FullAccess);
        await bench.AppendToSessionAsync(session.SessionId, new SessionModeChanged(SessionMode.Standard));
        Assert.Equal(SessionMode.Standard, (await bench.Reader.FindSessionAsync(session.SessionId, Ct))!.Mode);
        Assert.Equal(SessionMode.Standard, Assert.Single(await bench.Reader.ListSessionSummariesAsync(Ct)).Mode);
    }

    [Fact]
    public async Task In_locked_down_every_search_and_fetch_asks_and_in_full_access_none_does()
    {
        foreach ((SessionMode level, int asked) in ((SessionMode, int)[])[(SessionMode.Interactive, 3), (SessionMode.FullAccess, 0)])
        {
            await using KernelBench bench = await KernelBench.CreateAsync(
                ModelScript.Call(("c1", "web_search", """{"query":"release notes"}"""), ("c2", "web_fetch", Fetch), ("c3", "web_fetch", Fetch)),
                ModelScript.Say("Done."));
            bench.Tools.Environment = WithTiers(bench.Tools.Environment, ContainmentTier.WriteNet, ContainmentTier.HostControl);
            bench.Tools.On("web_search", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{}")));
            bench.Tools.On("web_fetch", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{}")));
            bench.Presenter.Approve().Approve().Approve();
            await bench.SetModeAsync(level);
            SessionActor session = await bench.StartSessionAsync();

            await session.PromptAsync("look it up", Ct);

            Assert.Equal(asked, bench.Presenter.Shown.Count);
            Assert.All(bench.Presenter.Shown, static view => Assert.Equal(AskReason.NetworkTier, Assert.Single(view.Reasons)));
            Assert.Equal(3, bench.Tools.ToolCalls.Count(static call => AccessLevels.IsWebTool(call.Tool)));
        }
    }

    [Fact]
    public async Task A_child_s_write_is_decided_by_the_level_as_the_parent_s_unasked_in_standard_and_asked_in_locked_down()
    {
        foreach ((SessionMode level, int writeQuestions) in ((SessionMode, int)[])[(SessionMode.Standard, 0), (SessionMode.Interactive, 1)])
        {
            var model = new ReactiveModel(
                _ => ModelScript.Call(("t1", "task", """{"profile":"implement","prompt":"Write notes.md."}""")),
                _ => ModelScript.Call(("w1", "write", """{"path":"notes.md","content":"A calculator.","expectedSha256":"absent"}""")),
                _ => ModelScript.Say("Written."),
                _ => ModelScript.Say("Done."));
            await using KernelBench bench = await KernelBench.CreateAsync();
            bench.ModelOverride = model;
            bench.Presenter.Approve().Approve().Approve();
            await bench.SetModeAsync(level);
            SessionActor session = await bench.StartSessionAsync();

            await session.PromptAsync("Have a helper write the notes.", Ct);

            Assert.Equal("A calculator.", bench.Tools.Files["notes.md"]);
            Assert.Equal(writeQuestions, bench.Presenter.Shown.Count(static view => string.Equals(view.Tool, "write", StringComparison.Ordinal)));
            Assert.Equal(level == SessionMode.Standard, bench.Presenter.Shown.Count == 0);
        }
    }

    [Fact]
    public async Task In_standard_no_search_or_fetch_asks_for_any_site_and_only_a_long_fetch_after_untrusted_content_does()
    {
        // The owner, 2026-12-03: "I also don't want models to be hindered in doing websearch, like what is even the purpose of that".
        string longUrl = "https://example.com/page?q=" + new string('x', 2_000);
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "web_search", """{"query":"release notes"}""")),
            ModelScript.Call(("c2", "web_fetch", Fetch)),
            ModelScript.Call(("c3", "web_fetch", """{"url":"https://example.org/page"}""")),
            ModelScript.Call(("c4", "web_search", """{"query":"more notes"}""")),
            ModelScript.Call(("c5", "web_fetch", Fetch)),
            ModelScript.Call(("c6", "shell", Shell)),
            ModelScript.Call(("c7", "web_fetch", "{\"url\":\"" + longUrl + "\"}")),
            ModelScript.Say("Done."));
        bench.Tools.Environment = WithTiers(bench.Tools.Environment, ContainmentTier.WriteNet, ContainmentTier.HostControl);
        bench.Tools.On("web_search", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{}")));
        bench.Tools.On("web_fetch", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, "{}")));
        bench.Presenter.Deny();
        await bench.SetModeAsync(SessionMode.Standard);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("look it up", Ct);

        // Search, site A, site B, search again, site A again: no question. The command read outside content; then the long URL asks.
        Assert.True((await bench.Reader.FindSessionAsync(session.SessionId, Ct))!.Tainted);
        ApprovalView asked = Assert.Single(bench.Presenter.Shown);
        Assert.Equal(("web_fetch", AskReason.TaintedEgress), (asked.Tool, Assert.Single(asked.Reasons)));
        Assert.Equal(2, bench.Tools.ToolCalls.Count(static call => string.Equals(call.Tool, "web_search", StringComparison.Ordinal)));
        Assert.Equal(3, bench.Tools.ToolCalls.Count(static call => string.Equals(call.Tool, "web_fetch", StringComparison.Ordinal)));
    }

    /// <summary>The bench's shell, blocked by the sandbox in the write tier (a named pipe) and passing with the user's rights.</summary>
    private static void Blocked(KernelBench bench)
    {
        bench.Tools.Environment = WithTiers(bench.Tools.Environment, ContainmentTier.WriteNet, ContainmentTier.HostControl);
        bench.Tools.On("shell", static call => ValueTask.FromResult(call.Call.Tier == ContainmentTier.HostControl
            ? ScriptedToolHost.Succeeded(call, ShellData(0, "Passed!", blocked: null), EffectCertainty.Committed)
            : ScriptedToolHost.Succeeded(call, ShellData(1, "System.IO.IOException: Access to the path is denied. at NamedPipeServerStream", blocked: "pipe"), EffectCertainty.Committed)));
    }

    private static string ShellData(int exitCode, string tail, string? blocked)
    {
        string digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(tail)));
        string note = blocked is null ? string.Empty : ",\"note\":\"dotnet test cannot run in this sandbox: it talks to each test application over a named pipe.\",\"blocked\":\"" + blocked + "\"";
        return $"{{\"shell\":\"powershell\",\"exitCode\":{exitCode},\"timedOut\":false,\"outputLimit\":false,\"outputBytes\":{tail.Length},\"outputSha256\":\"{digest}\",\"tail\":\"{tail}\"{note}}}";
    }

    private static ToolHostEnvironment WithTiers(ToolHostEnvironment environment, params ContainmentTier[] more) =>
        environment with { Tiers = [.. environment.Tiers.Union(more)] };

    /// <summary>What the model was told, in its last request, of the last call of <paramref name="tool"/> (a command: the result that names an exit code).</summary>
    private static string ResultOf(KernelBench bench, string tool) =>
        bench.Model.Requests[^1].Messages.OfType<ToolResultMessage>().Last(message => !string.Equals(tool, "shell", StringComparison.Ordinal) || message.Content.Contains("exit code", StringComparison.Ordinal)).Content;
}
