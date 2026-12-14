using System.Text.RegularExpressions;
using Ag1.Cli.Approvals;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;

namespace Ag1.Cli.Tests.Commands;

/// <summary>The other commands of design spec P3.4 contract 10: workspaces, sessions, the policy and the Host itself.</summary>
public sealed partial class AdminTests
{
    /// <summary>A refusal as a person reads it (audit 2026-12-02, P12): the Host's words, what to do next, and the error code last.</summary>
    [GeneratedRegex(@"^ag1s: [^A].+\. .+ \(error AG1-[A-Z]+-\d{3}\)$", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex ErrorLine();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(int Exit, ScriptedTerminal Terminal)> AgAsync(HostBench bench, params string[] args)
    {
        // A person at the console, who approves what the Host asks about the command (revision 19, S-P3-28).
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();
        return (await RunTests.AgAsync(bench, terminal, offline: true, args), terminal);
    }

    [Fact]
    public async Task A_workspace_is_granted_listed_and_revoked_by_its_directory()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard opening a folder asks nothing, and the question is what this tests.
        await LockDownAsync(bench);
        string root = bench.NewDirectory();

        (int granted, ScriptedTerminal grant) = await AgAsync(bench, "workspace", "grant", root);
        (_, ScriptedTerminal listed) = await AgAsync(bench, "workspace", "list");
        (int revoked, ScriptedTerminal revoke) = await AgAsync(bench, "workspace", "revoke", root);
        (_, ScriptedTerminal after) = await AgAsync(bench, "workspace", "list");
        (int again, ScriptedTerminal missing) = await AgAsync(bench, "workspace", "revoke", root);

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Failure), (granted, revoked, again));
        Assert.Contains("approved: workspace.grant", grant.MainScreen, StringComparison.Ordinal);
        Assert.Contains("\ngranted  wsp_", grant.MainScreen, StringComparison.Ordinal);
        Assert.Contains("  action   workspace.grant", grant.Output, StringComparison.Ordinal);
        Assert.Contains(root, listed.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\nrevoked  wsp_", revoke.MainScreen, StringComparison.Ordinal);
        Assert.Contains("  action   workspace.revoke", revoke.Output, StringComparison.Ordinal);
        Assert.Equal(string.Empty, after.Output);
        Assert.Contains("no workspace is granted", Assert.Single(after.Errors), StringComparison.Ordinal);
        Assert.Contains("is not a granted workspace", Assert.Single(missing.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Offline_a_client_without_a_console_asks_to_be_an_automation_client_and_is_refused_what_an_owner_may_do()
    {
        // Revision 19 (S-P3-36): offline makes no client an owner; this Host gives every client what it asks for.
        // Without a console nobody can be asked, so a host-control command is blocked and exits 4 (S-P3-28).
        await using HostBench bench = await HostBench.StartAsync(offline: true);
        var terminal = new ScriptedTerminal();
        string root = bench.NewDirectory();

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "workspace", "grant", root);
        int egress = await RunTests.AgAsync(bench, new ScriptedTerminal(), offline: true, "policy", "egress", "add", "https://example.com");

        Assert.Equal((ExitCodes.BlockedOnApproval, ExitCodes.BlockedOnApproval), (exit, egress));
        Assert.Contains("this terminal cannot be asked (it connects as automation)", Assert.Single(terminal.Errors), StringComparison.Ordinal);
        Assert.Empty(await bench.Grants.ListAsync(Ct));
    }

    [Fact]
    public async Task What_the_Host_refuses_is_reported_with_its_error_code_and_exits_1()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int exit, ScriptedTerminal terminal) = await AgAsync(bench, "workspace", "grant", Path.Combine(bench.NewDirectory(), "does-not-exist"));

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Matches(ErrorLine(), Assert.Single(terminal.Errors));
    }

    [Fact]
    public async Task Sessions_are_listed_resumed_after_a_restart_and_closed()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());

        // Only a session with work in flight is suspended by a restart (revision 145): this one was mid-turn when its Host crashed.
        SessionId session = (await bench.SessionLeftMidTurnByACrashAsync(owner, workspace.WorkspaceId)).SessionId;

        (_, ScriptedTerminal listed) = await AgAsync(bench, "session", "list");
        (int resumed, ScriptedTerminal resume) = await AgAsync(bench, "session", "resume", session.ToString());
        (int closed, ScriptedTerminal close) = await AgAsync(bench, "session", "close", session.ToString());
        (int twice, ScriptedTerminal second) = await AgAsync(bench, "session", "close", session.ToString());
        (int malformed, _) = await AgAsync(bench, "session", "resume", "not-an-id");

        Assert.Contains($"{session}  suspended", listed.Output, StringComparison.Ordinal);
        Assert.Equal($"{session}  active\n", resume.Output);
        Assert.Equal($"closed  {session}\n", close.Output);
        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Failure, ExitCodes.Usage), (resumed, closed, twice, malformed));
        Assert.Matches(ErrorLine(), Assert.Single(second.Errors));
    }

    [Fact]
    public async Task The_policy_shows_its_mode_and_its_rules()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        var rule = new PolicyRuleBody("shell", [new PolicyPredicateBody("shell", Domain.Policy.PredicateKind.Equal, "powershell"), new PolicyPredicateBody("cwd", Domain.Policy.PredicateKind.Prefix, "build")]);
        await owner.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("read-only", Add: [rule, new PolicyRuleBody("write", [])]));

        (int exit, ScriptedTerminal terminal) = await AgAsync(bench, "policy", "show");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("mode      read-only\n", terminal.Output, StringComparison.Ordinal);
        string shell = Assert.Single(terminal.Output.Split('\n'), static line => line.StartsWith("allow     shell when ", StringComparison.Ordinal));
        Assert.Contains("shell is 'powershell'", shell, StringComparison.Ordinal);
        Assert.Contains(" and ", shell, StringComparison.Ordinal);
        Assert.Contains("cwd starts with 'build'", shell, StringComparison.Ordinal);
        Assert.Contains("allow     write when always\n", terminal.Output, StringComparison.Ordinal);
        Assert.EndsWith("egress    none\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_origin_is_put_on_the_egress_list_shown_and_taken_off_again()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int added, ScriptedTerminal add) = await AgAsync(bench, "policy", "egress", "add", "https://Example.com");
        (int below, _) = await AgAsync(bench, "policy", "egress", "add", "https://*.example.org");
        (_, ScriptedTerminal shown) = await AgAsync(bench, "policy", "show");
        (int removed, ScriptedTerminal remove) = await AgAsync(bench, "policy", "egress", "remove", "https://example.com");
        (_, ScriptedTerminal after) = await AgAsync(bench, "policy", "show");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (added, below, removed));
        Assert.Contains("approved: policy.set", add.MainScreen, StringComparison.Ordinal);
        Assert.Contains("\nadded    https://example.com\nrevision  ", add.MainScreen, StringComparison.Ordinal);
        Assert.EndsWith("egress    https://*.example.org\negress    https://example.com\n", shown.Output, StringComparison.Ordinal);
        Assert.Contains("\nremoved  https://example.com\n", remove.MainScreen, StringComparison.Ordinal);
        Assert.EndsWith("rules     none\negress    https://*.example.org\n", after.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_policy_mode_command_changes_the_mode_after_the_Hosts_question()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int exit, ScriptedTerminal terminal) = await AgAsync(bench, "policy", "mode", "autonomous");

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("  action   policy.set", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("from standard to autonomous", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("\nmode      autonomous\n", terminal.MainScreen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_host_control_command_the_person_denies_changes_nothing_and_exits_1()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard opening a folder asks nothing, and the question is what this tests.
        await LockDownAsync(bench);
        var terminal = new ScriptedTerminal { IsInteractive = true, LineFor = static _ => "no" };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "workspace", "grant", bench.NewDirectory());

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.EndsWith(" (error AG1-POL-001)", Assert.Single(terminal.Errors), StringComparison.Ordinal);
        Assert.Contains("denied: workspace.grant", terminal.MainScreen, StringComparison.Ordinal);
        Assert.Empty(await bench.Grants.ListAsync(Ct));
    }

    [Fact]
    public async Task Offline_an_approval_script_answers_the_Hosts_question_after_every_field_is_written_out()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard opening a folder asks nothing, and the question is what this tests.
        await LockDownAsync(bench);
        string root = bench.NewDirectory();
        string script = Path.Combine(bench.NewDirectory("inputs"), "answers.txt");
        await File.WriteAllTextAsync(script, "approve\n", Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "workspace", "grant", root, "--approve-script", script);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("approval of workspace.grant, sha256:", terminal.Output, StringComparison.Ordinal);
        Assert.Contains($"Directory: {root}", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("Access: ", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("\x1b[?1049h", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("\ngranted  wsp_", terminal.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("http://example.com")]
    [InlineData("https://example.com/")]
    [InlineData("https://localhost")]
    [InlineData("https://10.0.0.1")]
    public async Task An_origin_that_is_not_one_is_named_before_the_Host_is_reached(string origin)
    {
        var terminal = new ScriptedTerminal { IsInteractive = true };
        var connector = new BenchConnector(pipeName: null);

        int exit = await CliApp.RunAsync(new CliContext(terminal, connector, Offline: false, "9.9.9", TimeProvider.System), ["policy", "egress", "add", origin], Ct);

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.Contains("an origin is written https://host", Assert.Single(terminal.Errors), StringComparison.Ordinal);
        Assert.Empty(connector.StartRequests);
    }

    [Fact]
    public async Task The_Host_reports_its_status_and_stops_when_asked()
    {
        await using HostBench bench = await HostBench.StartAsync();

        (int status, ScriptedTerminal shown) = await AgAsync(bench, "host", "status");
        (int started, _) = await AgAsync(bench, "host", "start");
        (int stopped, ScriptedTerminal stop) = await AgAsync(bench, "host", "stop");
        await bench.Stopped.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Success), (status, started, stopped));
        Assert.Contains("running  build test-host", shown.Output, StringComparison.Ordinal);
        Assert.Contains("offline", shown.Output, StringComparison.Ordinal);
        Assert.Contains("this terminal connects as owner", shown.Output, StringComparison.Ordinal);
        Assert.Equal("stopping\n", stop.Output);
    }

    [Theory]
    [InlineData("status", false, "the Host is not running")]
    [InlineData("stop", false, "the Host is not running")]
    [InlineData("start", true, "the Host could not be started")]
    public async Task Without_a_Host_the_host_commands_say_so_and_exit_1(string command, bool asksToStart, string message)
    {
        var terminal = new ScriptedTerminal();
        var connector = new BenchConnector(pipeName: null);

        int exit = await CliApp.RunAsync(new CliContext(terminal, connector, Offline: false, "9.9.9", TimeProvider.System), ["host", command], Ct);

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Contains(message, Assert.Single(terminal.Errors), StringComparison.Ordinal);
        Assert.Equal([asksToStart], connector.StartRequests);
    }

    [Theory]
    [InlineData("running", "  a turn is running")]
    [InlineData("needsApproval", "  a question waits for an answer")]
    [InlineData("idle", "")]
    [InlineData("stalled", "")]
    [InlineData(null, "")]
    public void The_session_list_says_when_a_session_is_busy(string? run, string expected)
    {
        Assert.Equal(expected, Ag1.Cli.Commands.SessionCommands.RunNote(run));
    }

    [Fact]
    public async Task The_version_is_printed_without_a_Host()
    {
        var terminal = new ScriptedTerminal();
        var connector = new BenchConnector(pipeName: null);

        int exit = await CliApp.RunAsync(new CliContext(terminal, connector, Offline: false, "9.9.9", TimeProvider.System), ["--version"], Ct);

        Assert.Equal((ExitCodes.Success, "ag1s 9.9.9\n"), (exit, terminal.Output));
        Assert.Empty(connector.StartRequests);
    }

    [Theory]
    [InlineData(TurnOutcome.EndTurn, false, ExitCodes.Success)]
    [InlineData(TurnOutcome.EndTurn, true, ExitCodes.BlockedOnApproval)]
    [InlineData(TurnOutcome.Failed, true, ExitCodes.BlockedOnApproval)]
    [InlineData(TurnOutcome.Failed, false, ExitCodes.Failure)]
    [InlineData(TurnOutcome.Cancelled, false, ExitCodes.Failure)]
    [InlineData(TurnOutcome.MaxTokens, false, ExitCodes.Failure)]
    [InlineData(TurnOutcome.Refusal, false, ExitCodes.Failure)]
    [InlineData(TurnOutcome.RequestLimit, false, ExitCodes.Failure)]
    public void The_exit_code_says_how_the_turn_ended(TurnOutcome outcome, bool blocked, int expected) =>
        Assert.Equal(expected, ExitCodes.For(new TurnResultBody(new TurnId(1), outcome, 1, string.Empty, blocked)));

    [Fact]
    public void A_turn_cut_at_a_request_limit_says_how_far_it_got_and_that_a_message_carries_on()
    {
        // Row D-P8-122: only a goal's turn or a session with a cap of its own is cut, and the words say what to do.
        Assert.Equal("the turn stopped after 50 model requests; send a message in this session to carry on", Ag1.Cli.Commands.TurnSession.RequestLimitNote(50));
        Assert.Equal("the turn stopped at its limit of model requests; send a message in this session to carry on", Ag1.Cli.Commands.TurnSession.RequestLimitNote(0));
    }

    [Fact]
    public void An_approval_script_answers_in_order_and_denies_when_it_runs_out()
    {
        ApprovalScript script = ApprovalScript.Parse("# the first two\r\napprove\n\n  deny  \napprove\n");

        Assert.Equal(
            [ApprovalDecision.Approve, ApprovalDecision.Deny, ApprovalDecision.Approve, ApprovalDecision.Deny, ApprovalDecision.Deny],
            Enumerable.Range(0, 5).Select(_ => script.Next()));
        Assert.Throws<FormatException>(() => ApprovalScript.Parse("approve\nyes\n"));
    }

    /// <summary>Makes the default level Locked down, as the owner would; the bench's own client approves the question.</summary>
    private static async Task LockDownAsync(HostBench bench)
    {
        await using TestClient owner = await bench.ConnectAsync();
        await owner.SetModeAsync("locked-down");
    }
}
