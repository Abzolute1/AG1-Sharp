using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// A goal's limits and its pause from the command line (the owner, 2026-12-05, row D-P8-115): <c>ag1s run --goal --no-limit</c> starts a
/// goal with none; <c>ag1s goal pause</c> pauses it and <c>ag1s goal resume</c> resumes it under new limits; both are the owner's, and a
/// terminal whose input or output is redirected is told so, with what to do instead.
/// </summary>
public sealed class GoalLimitCommandTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_run_with_no_limit_starts_a_goal_without_any_and_no_limit_needs_a_goal()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        string transcript = Path.Combine(bench.NewDirectory("inputs"), "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(ModelScript.Say("Started."), ModelScript.Say("Waiting."), ModelScript.Say("Waiting.")), Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };
        var alone = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "run", "--workspace", root, "--goal", "Tidy the notes", "--no-limit", "--transcript", transcript);
        int usage = await RunTests.AgAsync(bench, alone, offline: true, "run", "--workspace", root, "--prompt", "hi", "--no-limit");

        Assert.Equal((ExitCodes.Success, ExitCodes.Usage), (exit, usage));
        Assert.Equal(GoalBudgets.Unlimited, Assert.Single((await bench.EventsAsync()).OfType<GoalStarted>()).Budgets);
        Assert.Contains("--no-limit", alone.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Goal_pause_and_goal_resume_with_new_limits_answer_for_the_owner_and_a_redirected_terminal_is_told_what_to_do()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        // Three bare answers leave the goal working and waiting; the harness's turn after the resume finds no answer left.
        SessionInfoBody session = await owner.CreateSessionAsync(
            (await bench.Grants.ListAsync(Ct))[0].WorkspaceId,
            HostBench.Script(ModelScript.Say("One."), ModelScript.Say("Two."), ModelScript.Say("Three.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Budgets: new GoalBudgetBody(ToolCalls: 40)));
        string answers = Path.Combine(bench.NewDirectory("inputs"), "a.txt");
        await File.WriteAllTextAsync(answers, "approve\n", Ct);
        var redirected = new ScriptedTerminal { IsInteractive = false };
        var pause = new ScriptedTerminal { IsInteractive = true };
        var resume = new ScriptedTerminal { IsInteractive = true };
        var wrong = new ScriptedTerminal { IsInteractive = true };

        int refused = await RunTests.AgAsync(bench, redirected, offline: true, "goal", "pause", session.SessionId.ToString());
        int paused = await RunTests.AgAsync(bench, pause, offline: true, "goal", "pause", session.SessionId.ToString());
        int both = await RunTests.AgAsync(bench, wrong, offline: true, "goal", "resume", session.SessionId.ToString(), "--no-limit", "--tool-calls", "5");
        int resumed = await RunTests.AgAsync(bench, resume, offline: true, "goal", "resume", session.SessionId.ToString(), "--tool-calls", "90", "--hours", "2", "--approve-script", answers);

        Assert.Equal((ExitCodes.BlockedOnApproval, ExitCodes.Success, ExitCodes.Usage, ExitCodes.Success), (refused, paused, both, resumed));
        string why = string.Join('\n', redirected.Errors);
        Assert.Contains("pausing a goal is the owner's", why, StringComparison.Ordinal);
        Assert.Contains("because its input or output is redirected. Run it at a console whose input and output are not redirected. Nothing was changed.", why, StringComparison.Ordinal);
        Assert.Contains("give --no-limit alone, or the limits you want", wrong.Errors[0], StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        GoalStarted goal = Assert.Single(events.OfType<GoalStarted>());
        Assert.Contains($"paused goal {goal.GoalId} of {session.SessionId}", pause.Output, StringComparison.Ordinal);
        Assert.Contains($"resumed goal {goal.GoalId} of {session.SessionId}", resume.Output, StringComparison.Ordinal);
        Assert.Equal(new GoalPaused(goal.GoalId), Assert.Single(events.OfType<GoalPaused>()));

        // The limits given replace their own; those not given stay as they were, here without a limit.
        Assert.Equal(GoalBudgets.Unlimited with { ToolCalls = 90, WallClockMs = 7_200_000 }, Assert.Single(events.OfType<GoalResumed>()).Budgets);
    }
}
