using System.Text.RegularExpressions;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// A goal from the command line (design spec P4.4 contract 1; plan revision 43, G2): <c>ag1s run --goal</c> starts
/// the goal in the run's first turn against a real Host and the native tool host; a planned goal changes no file;
/// the goal's options need <c>--goal</c>; <c>ag1s goal cancel</c> takes a session id.
/// </summary>
public sealed partial class GoalRunTests
{
    private const string Write = """{"path":"plan.md","content":"# Plan\n","expectedSha256":"absent"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_run_with_a_planned_goal_starts_it_in_its_first_turn_and_changes_no_file()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        await File.WriteAllTextAsync(Path.Combine(root, "SPEC.md"), "# Notes\none\ntwo\n", Ct);
        string inputs = bench.NewDirectory("inputs");
        string transcript = Path.Combine(inputs, "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Call(("c1", "write", Write)), ModelScript.Say("Planned."), ModelScript.Say("Planned."), ModelScript.Say("Planned."), ModelScript.Say("Planned.")), Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(
            bench, terminal, offline: true,
            "run", "--workspace", root, "--goal", "Tidy the notes", "--criterion", "nothing breaks", "--criterion", "it reads well", "--plan-first", "--spec", "SPEC.md", "--transcript", transcript);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.False(File.Exists(Path.Combine(root, "plan.md")));
        // The goal's turn, then the conversation goes on in the same session until the end of input.
        Assert.EndsWith("Planned.\n\n\u203a ", terminal.Output, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal(("Tidy the notes", GoalMode.PlanFirst, false), (started.Objective, started.Mode, started.AllowTestChanges));
        Assert.Equal(["nothing breaks", "it reads well"], started.Criteria);
        // The specification is recorded with the goal as it was at its start (2026-12-10).
        GoalSpecFile spec = Assert.Single(started.Specs!);
        Assert.Equal(("SPEC.md", 3), (spec.Path, spec.Lines));
        // While the goal is planned write is not shown, and a call of it is refused before it reaches the policy (2026-12-10).
        Assert.Contains(events.OfType<OpProposed>(), static proposed => proposed.Kind is "write.refused");
    }

    [Fact]
    public async Task A_rigorous_run_starts_a_rigorous_goal_and_a_plain_one_writes_no_such_member()
    {
        // 2026-12-10: --rigorous reaches the goal's start through the Host; a workspace without a Node project pins no strength check, and
        // every rigorous goal pins its review.
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        string inputs = bench.NewDirectory("inputs");
        string transcript = Path.Combine(inputs, "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Say("Planned."), ModelScript.Say("Planned."), ModelScript.Say("Planned."), ModelScript.Say("Planned.")), Ct);

        int exit = await RunTests.AgAsync(
            bench, new ScriptedTerminal { IsInteractive = true }, offline: true, "run", "--workspace", root, "--goal", "Tidy the notes", "--plan-first", "--rigorous", "--transcript", transcript);

        Assert.Equal(ExitCodes.Success, exit);
        GoalStarted started = Assert.Single((await bench.EventsAsync()).OfType<GoalStarted>());
        Assert.True(started.Rigorous);
        Assert.DoesNotContain(started.Verifiers, static pinned => pinned.Kind == VerifierKind.Strength);
        Assert.Equal(("review", VerifierKind.Review), Assert.Single(started.Verifiers) is var review ? (review.VerifierId, review.Kind) : default);
    }

    [Fact]
    public async Task The_goal_options_need_a_goal_and_goal_cancel_or_continue_need_a_session_id()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        var terminal = new ScriptedTerminal { IsInteractive = true };
        var cancel = new ScriptedTerminal { IsInteractive = true };
        var continueGoal = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--prompt", "hi", "--plan-first");
        int cancelled = await RunTests.AgAsync(bench, cancel, offline: true, "goal", "cancel", "not-a-session");
        int continued = await RunTests.AgAsync(bench, continueGoal, offline: true, "goal", "continue", "not-a-session");

        Assert.Equal((ExitCodes.Usage, ExitCodes.Usage, ExitCodes.Usage), (exit, cancelled, continued));
        Assert.Contains("--criterion, --requirement, --spec, --plan-first, --no-plan-offer, --allow-test-changes, --rigorous and --no-limit belong to a goal; give --goal too.", terminal.Errors[0], StringComparison.Ordinal);
        Assert.Contains("that is not a session id", cancel.Errors[0], StringComparison.Ordinal);
        Assert.Contains("that is not a session id", continueGoal.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_long_objective_starts_a_goal_from_the_command_line_and_one_longer_than_a_command_line_from_a_file()
    {
        // Row D-P8-119: no length of the CLI's own; --goal-file takes a whole specification, which no Windows command line holds.
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        string inputs = bench.NewDirectory("inputs");
        string transcript = Path.Combine(inputs, "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Say("On it."), ModelScript.Say("Waiting."), ModelScript.Say("Waiting.")), Ct);
        string typed = string.Concat(Enumerable.Repeat("Tidy one more note and keep its links. ", 520))[..20_000];
        string spec = string.Concat(Enumerable.Repeat("The notes say where each link goes.\n", 1_400))[..50_000];
        string file = Path.Combine(inputs, "spec.md");
        await File.WriteAllTextAsync(file, spec, Ct);

        int fromLine = await RunTests.AgAsync(bench, new ScriptedTerminal { IsInteractive = true }, offline: true, "run", "--workspace", root, "--goal", typed, "--transcript", transcript);
        int fromFile = await RunTests.AgAsync(bench, new ScriptedTerminal { IsInteractive = true }, offline: true, "run", "--workspace", root, "--goal-file", file, "--transcript", transcript);
        var both = new ScriptedTerminal { IsInteractive = true };
        int refused = await RunTests.AgAsync(bench, both, offline: true, "run", "--workspace", root, "--goal", "x", "--goal-file", file);

        Assert.Equal((ExitCodes.Success, ExitCodes.Success, ExitCodes.Usage), (fromLine, fromFile, refused));
        Assert.Equal([typed, spec], (await bench.EventsAsync()).OfType<GoalStarted>().Select(static started => started.Objective), StringComparer.Ordinal);
        Assert.Contains("give --goal or --goal-file, not both.", both.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_with_a_goal_shows_the_owner_the_activation_of_a_file_verifier_and_activates_it_on_the_typed_phrase()
    {
        // Plan revision 45, R12: the question names its session, so the run attending the session shows it.
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        Ag1.Domain.Containment.WorkspaceGrant grant = await bench.GrantAsync(root);
        Directory.CreateDirectory(Path.Combine(root, ".ag1s"));
        await File.WriteAllTextAsync(Path.Combine(root, ".ag1s", "verify.json"), """{"verifiers":[{"id":"lint","test":{"program":"lint.exe","arguments":["--all"]}}]}""", Ct);
        string toolchain = bench.NewDirectory("toolchain");
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(toolchain, "lint.exe"));
        await bench.Grants.GrantToolchainAsync(grant.WorkspaceId, toolchain, Ct);
        string inputs = bench.NewDirectory("inputs");
        string transcript = Path.Combine(inputs, "t.jsonl");
        // The harness follows each goal turn that only answers with its own (plan revision 171), until three bare answers in a row.
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Say("Started."), ModelScript.Say("Waiting."), ModelScript.Say("Waiting.")), Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true, LineFor = static screen => AskedLast(screen) ? Phrase().Matches(screen)[^1].Value : null };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--goal", "Lint clean", "--transcript", transcript);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Contains("verifier.activate", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("lint.test", terminal.Output, StringComparison.Ordinal);

        // The harness's own turns are one quiet line each, never shown as the owner's words (plan revision 171).
        Assert.Contains("Goal continued, turn 2", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("Goal continued, turn 3", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("From the harness", terminal.Output, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        int start = events.Select((payload, index) => (payload, index)).First(static pair => pair.payload is GoalStarted).index;
        Assert.IsType<ApprovalControlConsumed>(events[start - 1]);
        Assert.Contains(((GoalStarted)events[start]).Verifiers, static pinned => string.Equals(pinned.VerifierId, "lint.test", StringComparison.Ordinal));
    }

    /// <summary>Whether the screen ends on a question rather than on the prompt that follows a turn.</summary>
    private static bool AskedLast(string screen) =>
        screen.LastIndexOf("asks for your approval", StringComparison.Ordinal) > screen.LastIndexOf("› ", StringComparison.Ordinal);

    [GeneratedRegex("approve [0-9a-f]{6}", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Phrase();
}
