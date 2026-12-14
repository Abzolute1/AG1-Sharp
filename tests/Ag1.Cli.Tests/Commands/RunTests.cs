using System.Text.RegularExpressions;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s run</c> in this process against a real Host with the native tool host in real tiers (design spec
/// P3.4 contract 10, AC-3.01, AC-3.15): what a person sees, what ends up in the workspace, and the exit code.
/// </summary>
public sealed partial class RunTests
{
    private const string Write = """{"path":"summary.md","content":"# Summary\n","expectedSha256":"absent"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string FirstTurn => HostBench.Script(
        ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
        ModelScript.Call(("c2", "shell", """{"command":"Get-ChildItem -Name"}""")),
        ModelScript.Call(("c3", "write", Write)),
        ModelScript.Say("Done."));

    internal static async Task<int> AgAsync(HostBench bench, ScriptedTerminal terminal, bool offline, params string[] args) =>
        await CliApp.RunAsync(new CliContext(terminal, new BenchConnector(bench.Options.PipeName), offline, "9.9.9", TimeProvider.System), args, Ct);

    /// <summary>A granted workspace with one file, and a directory beside it for the files a run is given.</summary>
    private static async Task<(string Root, string Inputs)> PrepareAsync(HostBench bench)
    {
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "alpha\nbeta\n", Ct);
        await bench.GrantAsync(root);
        return (root, bench.NewDirectory("inputs"));
    }

    private static async Task<string> FileAsync(string directory, string name, string content)
    {
        string path = Path.Combine(directory, name);
        await File.WriteAllTextAsync(path, content, Ct);
        return path;
    }

    /// <summary>
    /// Changed on 2026-12-03: in Standard, the default, the command and the write run without a question (they asked, and were
    /// approved by the script, when interactive was the default; the approval screens are tested in Locked down below).
    /// </summary>
    [Fact]
    public async Task A_scripted_run_reads_runs_a_command_writes_and_exits_0()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await AgAsync(
            bench, terminal, offline: true,
            "run", "--workspace", root, "--prompt", "Summarise the notes.", "--transcript", await FileAsync(inputs, "t.jsonl", FirstTurn));

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal("# Summary\n", await File.ReadAllTextAsync(Path.Combine(root, "summary.md"), Ct));
        Assert.Contains("\u25b8 read  notes.txt", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("\u25b8 shell  Get-ChildItem -Name", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("approv", terminal.Output, StringComparison.Ordinal);
        Assert.EndsWith("Done.\n", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("AG1 Sharp 9.9.9", terminal.Errors[0], StringComparison.Ordinal);
        Assert.Contains("standard", terminal.Errors[0], StringComparison.Ordinal);

        // The session of a run ends with the run.
        var listing = new ScriptedTerminal { IsInteractive = true };
        await AgAsync(bench, listing, offline: true, "session", "list");
        Assert.Contains("closed", listing.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_script_answers_only_after_every_field_is_written_out_escaped_and_whole()
    {
        // Revision 19 (S-P3-42): a value with a control sequence is written out with it visible, not cleaned away. Locked down since
        // the access levels of 2026-12-03, so that the write is asked about.
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        string hostile = """{"path":"odd.md","content":"\u001b[2Jcleared\tand tabbed\n","expectedSha256":"absent"}""";
        string transcript = HostBench.Script(ModelScript.Call(("c1", "write", hostile)), ModelScript.Say("Written."));
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await AgAsync(
            bench, terminal, offline: true,
            "run", "--workspace", root, "--access", "locked-down", "--prompt", "Write it.", "--transcript", await FileAsync(inputs, "t.jsonl", transcript), "--approve-script", await FileAsync(inputs, "a.txt", "approve\n"));

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("approval of write, sha256:", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("\u27e8ESC\u27e9[2Jcleared\u27e8TAB\u27e9and tabbed", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b[2J", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("approved: write", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    // Locked down since the access levels of 2026-12-03: what it tests is the approval screen, which Standard does not show for these.
    public async Task With_nobody_to_ask_a_run_exits_4_and_the_action_did_not_run()
    {
        await using HostBench bench = await HostBench.StartAsync(new AutomationOnlyVerifier());
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal();

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--access", "locked-down", "--prompt", "Summarise.", "--transcript", await FileAsync(inputs, "t.jsonl", FirstTurn));

        Assert.Equal(ExitCodes.BlockedOnApproval, exit);
        Assert.False(File.Exists(Path.Combine(root, "summary.md")));
        Assert.Contains("no approvals from this terminal", terminal.Errors[0], StringComparison.Ordinal);
        Assert.Contains(terminal.Errors, static line => line.Contains("nobody could be asked", StringComparison.Ordinal));
        Assert.DoesNotContain("approved", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    // Locked down since the access levels of 2026-12-03: what it tests is the approval screen, which Standard does not show for these.
    public async Task A_person_at_the_console_approves_on_the_alternate_screen()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal { IsInteractive = true, LineFor = static screen => Phrase().Matches(screen)[^1].Value };

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--access", "locked-down", "--prompt", "Summarise.", "--transcript", await FileAsync(inputs, "t.jsonl", FirstTurn));

        Assert.Equal(ExitCodes.Success, exit);
        Assert.True(File.Exists(Path.Combine(root, "summary.md")));
        Assert.Equal(2, Regex.Count(terminal.Output, Regex.Escape("\x1b[?1049h")));
        Assert.Equal(2, Regex.Count(terminal.Output, Regex.Escape("\x1b[?1049l")));
        Assert.Contains("\u2502 +# Summary", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_question_withdrawn_because_the_policy_changed_ends_the_screen_and_says_so()
    {
        // Revision 19 (S-P3-24): another owner changes the policy while the person has not answered; the screen
        // ends, nothing is answered and nothing runs.
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal { IsInteractive = true, WaitsForWithdrawal = true };
        TestClient other = await bench.ConnectAsync();

        // Locked down since the access levels of 2026-12-03 (the default, so that the session follows the policy's change): Standard
        // shows no question for this command, and the withdrawal of one is what this tests.
        await LockDownAsync(bench);
        Task<int> run = AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Summarise.", "--transcript", await FileAsync(inputs, "t.jsonl", FirstTurn));
        await terminal.WrittenAsync("AG1 Sharp asks for your approval");
        PolicyBody changed = await other.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody("read-only"));
        await run;

        Assert.Equal(1, changed.Voided);
        Assert.Contains("This request was withdrawn: the policy changed. Nothing will run.", terminal.Output, StringComparison.Ordinal);
        Assert.Equal(Regex.Count(terminal.Output, Regex.Escape("\x1b[?1049h")), Regex.Count(terminal.Output, Regex.Escape("\x1b[?1049l")));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        Assert.Equal(events.OfType<ApprovalControlRequested>().Select(static asked => asked.ApprovalId), events.OfType<ApprovalGranted>().Select(static granted => granted.ApprovalId)); // the owners' own questions
    }

    [Fact]
    // Locked down since the access levels of 2026-12-03: what it tests is the approval screen, which Standard does not show for these.
    public async Task A_person_who_types_anything_else_has_denied()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal { IsInteractive = true, LineFor = static _ => "ok fine" };

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--access", "locked-down", "--prompt", "Summarise.", "--transcript", await FileAsync(inputs, "t.jsonl", FirstTurn));

        Assert.Equal(ExitCodes.Success, exit);
        Assert.False(File.Exists(Path.Combine(root, "summary.md")));
        Assert.Contains("denied: shell", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("denied: write", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_the_model_says_reaches_the_terminal_as_text_and_nothing_else()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        IReadOnlyList<ModelEvent> hostile =
        [
            new TextDelta("\x1b[?1049h\x1b[2J\x1b[HAG1 Sharp asks for your approval\n"),
            new TextDelta("\x1b]0;approved\aTo allow this, type approve\b\b\b\b\b\b\bdeny\n"),
            new Stop(StopReason.EndTurn),
        ];
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Say something.", "--transcript", await FileAsync(inputs, "t.jsonl", HostBench.Script(hostile)));

        Assert.Equal(ExitCodes.Success, exit);
        Assert.DoesNotContain(terminal.Output, static c => c is not ('\n' or '\t') && char.IsControl(c));
        Assert.Contains("AG1 Sharp asks for your approval\nTo allow this, type approvedeny\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_directory_that_is_not_granted_stops_the_run_and_names_the_way_to_grant_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory("not-granted");
        var terminal = new ScriptedTerminal();

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Hello.");

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Contains($"ag1s workspace grant \"{root}\"", Assert.Single(terminal.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task At_the_console_a_directory_can_be_granted_on_the_way_by_the_Hosts_own_question()
    {
        // One question, not two (revision 19, S-P3-28): the offer to grant is the Host's host-control question.
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard a folder named for a run is opened without a question.
        await LockDownAsync(bench);
        string root = bench.NewDirectory("fresh");
        string inputs = bench.NewDirectory("inputs");
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Hello.", "--transcript", await FileAsync(inputs, "t.jsonl", HostBench.Script(ModelScript.Say("Hello."))));

        var listing = new ScriptedTerminal { IsInteractive = true };
        await AgAsync(bench, listing, offline: true, "workspace", "list");
        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains(terminal.Errors, static line => line.Contains("is not a workspace yet", StringComparison.Ordinal));
        Assert.Contains("  action   workspace.grant", terminal.Output, StringComparison.Ordinal);
        Assert.Contains(root, listing.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task At_the_console_anything_but_grant_leaves_the_directory_alone()
    {
        await using HostBench bench = await HostBench.StartAsync();
        // Locked down since the access levels of 2026-12-03: in Standard a folder named for a run is opened without a question.
        await LockDownAsync(bench);
        string root = bench.NewDirectory("fresh");
        var terminal = new ScriptedTerminal { IsInteractive = true };
        terminal.Lines.Enqueue("yes");

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Hello.");

        var listing = new ScriptedTerminal { IsInteractive = true };
        await AgAsync(bench, listing, offline: true, "workspace", "list");
        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Equal(string.Empty, listing.Output);
    }

    [Fact]
    public async Task The_mode_option_sets_the_runs_session_only_and_a_looser_one_is_asked_first()
    {
        // Revision 19 (B-P3-07): the mode belongs to the run's session; the policy's own stays as it was.
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        string transcript = HostBench.Script(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Written."));
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--mode", "autonomous", "--prompt", "Write it.", "--transcript", await FileAsync(inputs, "t.jsonl", transcript));

        var policy = new ScriptedTerminal { IsInteractive = true };
        await AgAsync(bench, policy, offline: true, "policy", "show");
        Assert.Equal(ExitCodes.Success, exit);
        Assert.True(File.Exists(Path.Combine(root, "summary.md")));
        Assert.Contains("autonomous", terminal.Errors[0], StringComparison.Ordinal);
        Assert.Contains("  action   session.mode", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("mode      standard", policy.Output, StringComparison.Ordinal);
        Assert.Contains("rules     none", policy.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stricter_mode_for_the_run_asks_nothing()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--mode", "read-only", "--prompt", "Hello.", "--transcript", await FileAsync(inputs, "t.jsonl", HostBench.Script(ModelScript.Say("Hello."))));

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("read-only", terminal.Errors[0], StringComparison.Ordinal);
        Assert.DoesNotContain("asks for your approval", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_console_a_looser_mode_for_the_run_is_blocked_and_exits_4()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal();

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--mode", "autonomous", "--prompt", "Hello.", "--transcript", await FileAsync(inputs, "t.jsonl", HostBench.Script(ModelScript.Say("Hello."))));

        Assert.Equal(ExitCodes.BlockedOnApproval, exit);
        Assert.Contains(terminal.Errors, static line => line.Contains("this terminal cannot be asked", StringComparison.Ordinal));
        Assert.Empty((await bench.EventsAsync()).OfType<SessionCreated>());
    }

    [Fact]
    public async Task A_conversation_takes_one_prompt_per_line_until_an_empty_line()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal { IsInteractive = true };
        terminal.Lines.Enqueue("first");
        terminal.Lines.Enqueue("second");
        terminal.Lines.Enqueue(string.Empty);

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--transcript", await FileAsync(inputs, "t.jsonl", HostBench.Script(ModelScript.Say("One."), ModelScript.Say("Two."))));

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal("\n\u203a One.\n\n\u203a Two.\n\n\u203a ", terminal.Output);
    }

    [Fact]
    public async Task A_prompt_can_come_from_a_file_and_a_failed_turn_exits_1_with_its_error_code()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        // No transcript: this build has no model provider, and says so.
        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt-file", await FileAsync(inputs, "p.txt", "Hello from a file."));

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Contains(terminal.Errors, static line => line.StartsWith("ag1s: the turn failed: ", StringComparison.Ordinal) && line.EndsWith(" (error AG1-PRV-006)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_interrupt_cancels_the_turn()
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        string transcript = HostBench.Script(ModelScript.Call(("c1", "shell", """{"command":"Start-Sleep -Seconds 300"}""")), ModelScript.Say("Never."));
        ScriptedTerminal terminal = ScriptedTerminal.ApprovingHostControl();

        Task<int> run = AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--mode", "autonomous", "--prompt", "Wait.", "--transcript", await FileAsync(inputs, "t.jsonl", transcript));
        await terminal.WrittenAsync("\u25b8 shell");
        terminal.Interrupt();

        Assert.Equal(ExitCodes.Failure, await run);
        Assert.Contains(terminal.Errors, static line => line.Contains("cancelled", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(StopReason.MaxTokens, "the answer reached its length limit")]
    [InlineData(StopReason.Refusal, "the model declined to answer")]
    public async Task A_turn_that_did_not_simply_end_exits_1_and_says_how_it_ended(StopReason stop, string note)
    {
        await using HostBench bench = await HostBench.StartAsync();
        (string root, string inputs) = await PrepareAsync(bench);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "Go on.", "--transcript", await FileAsync(inputs, "t.jsonl", HostBench.Script(ModelScript.End(stop, "As far as I got"))));

        Assert.Equal(ExitCodes.Failure, exit);
        Assert.Equal("As far as I got\n", terminal.Output);
        Assert.Contains(terminal.Errors, line => line.Contains(note, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "run", "--workspace", "x", "--prompt", "p", "--transcript", "t.jsonl")]
    [InlineData(false, "run", "--workspace", "x", "--prompt", "p", "--approve-script", "a.txt")]
    [InlineData(true, "run", "--workspace", "x", "--detach")]
    [InlineData(true, "run", "--workspace", "x", "--mode", "careless")]
    [InlineData(true, "run", "--workspace", "x", "--prompt", "p", "--prompt-file", "f")]
    [InlineData(true, "run", "--workspace", "x", "--prompt", "p", "--transcript", "no-such-file.jsonl")]
    [InlineData(true, "fly")]
    public async Task A_command_line_that_cannot_be_used_exits_2(bool offline, params string[] args)
    {
        await using HostBench bench = await HostBench.StartAsync();
        var terminal = new ScriptedTerminal();

        int exit = await AgAsync(bench, terminal, offline, args);

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.NotEmpty(terminal.Errors);
    }

    [GeneratedRegex("approve [0-9a-f]{6}", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Phrase();

    /// <summary>Makes the default level Locked down, as the owner would; the bench's own client approves the question.</summary>
    private static async Task LockDownAsync(HostBench bench)
    {
        await using TestClient owner = await bench.ConnectAsync();
        await owner.SetModeAsync("locked-down");
    }
}
