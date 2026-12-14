using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// A session's goal in plain words on <c>ag1s session list</c> and on the summary line of <c>ag1s session read</c> (2026-12-10): its
/// state, and for a stall or a pause why and what goes on.
/// </summary>
public sealed class GoalStateLineTests
{
    private static readonly SessionId Session = new(5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, null, null, null, null)]
    [InlineData("planning", SessionRunStates.Running, null, "planning", "planning")]
    [InlineData("planSubmitted", SessionRunStates.Idle, null, "planWaitsForApproval", "its plan waits for your approval")]
    [InlineData("executing", SessionRunStates.Running, null, "working", "working")]
    [InlineData("executing", SessionRunStates.NeedsApproval, null, "working", "working")]
    [InlineData("executing", SessionRunStates.Idle, null, "workingNoTurn", "working, but no turn runs now; 'ag1s goal continue ses_00000000000000000000000000000005' starts the next")]
    [InlineData("verifying", SessionRunStates.Running, null, "checking", "checking its work")]
    [InlineData("committing", SessionRunStates.Running, null, "completing", "completing")]
    [InlineData("reviewRequired", SessionRunStates.ReviewRequired, null, "waitingForReview", "waits for your review; 'ag1s goal review ses_00000000000000000000000000000005 accept|return' answers it")]
    [InlineData("stalled", SessionRunStates.Stalled, "noProgress", "stalled", "stalled: no progress in three turns in a row; 'ag1s goal resume ses_00000000000000000000000000000005' goes on")]
    [InlineData("stalled", SessionRunStates.Stalled, "repetition", "stalled", "stalled: the repetition guard blocked the same call a second time; 'ag1s goal resume ses_00000000000000000000000000000005' goes on")]
    [InlineData("stalled", SessionRunStates.Stalled, "usageUnresolved", "stalled", "stalled: requests never reported their usage; 'ag1s budget resolve' reviews them; 'ag1s goal resume ses_00000000000000000000000000000005' goes on")]
    [InlineData("stalled", SessionRunStates.Stalled, null, "stalled", "stalled; 'ag1s goal resume ses_00000000000000000000000000000005' goes on")]
    [InlineData("stalled", SessionRunStates.Paused, "paused", "paused", "paused by the owner; 'ag1s goal resume ses_00000000000000000000000000000005' goes on")]
    [InlineData("stalled", SessionRunStates.PausedAtLimit, "budgetExhausted", "pausedAtLimit", "paused at a limit of its budget; 'ag1s goal resume ses_00000000000000000000000000000005' with new limits goes on")]
    [InlineData("completed", SessionRunStates.Idle, null, "completed", "completed")]
    [InlineData("abandoned", SessionRunStates.Idle, null, "abandoned", "abandoned")]
    public void Each_phase_reads_as_its_state_in_plain_words(string? phase, string? run, string? reason, string? state, string? words)
    {
        var one = new SessionInfoBody(Session, new WorkspaceId(1), "active", false, Run: run, Goal: phase);

        Assert.Equal(state, GoalStates.State(one));
        Assert.Equal(words, GoalStates.Words(one, reason));
    }

    [Fact]
    public void The_summary_line_keeps_what_it_said_and_adds_the_goal_last()
    {
        var waiting = new SessionInfoBody(Session, new WorkspaceId(1), "active", false, "standard", SessionRunStates.ReviewRequired, "Tidy the notes", Goal: "reviewRequired");
        var plain = new SessionInfoBody(Session, new WorkspaceId(1), "active", false, Run: SessionRunStates.Running);

        Assert.Equal("ses_00000000000000000000000000000005  active     Tidy the notes  standard  goal waits for your review; 'ag1s goal review ses_00000000000000000000000000000005 accept|return' answers it", SessionCommands.Line(waiting, null));
        Assert.Equal("ses_00000000000000000000000000000005  active     (no prompt yet)  a turn is running", SessionCommands.Line(plain, null));
    }

    [Fact]
    public async Task A_stalled_goal_is_listed_with_why_and_the_session_read_begins_with_that_line()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CreateSessionAsync(
            (await bench.Grants.ListAsync(Ct))[0].WorkspaceId,
            HostBench.Script(Look(1), ModelScript.Say("One."), Look(2), ModelScript.Say("Two."), Look(3), ModelScript.Say("Three.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes"));
        // The harness carries the goal through its three turns by itself (plan revision 171), and the answer comes after the stall.

        var list = new ScriptedTerminal();
        var read = new ScriptedTerminal();
        int listed = await RunTests.AgAsync(bench, list, offline: true, "session", "list");
        int shown = await RunTests.AgAsync(bench, read, offline: true, "session", "read", session.SessionId.ToString(), "--turns", "1");

        Assert.Equal((ExitCodes.Success, ExitCodes.Success), (listed, shown));
        string line = $"{session.SessionId}  active     Tidy the notes  goal stalled: no progress in three turns in a row; 'ag1s goal resume {session.SessionId}' goes on\n";
        Assert.Contains(line, list.Output, StringComparison.Ordinal);
        Assert.StartsWith("=== session " + line, read.Output, StringComparison.Ordinal);
    }

    /// <summary>
    /// A stalled goal whose <c>goal.read</c> fails (review of 2026-12-10) is shown as unknown with the error's code, and the session is still
    /// listed: the installer and the dev runner read <c>session list</c> to learn whether a turn runs, so one goal must not hide every session.
    /// </summary>
    [Fact]
    public async Task A_stalled_goal_whose_read_fails_is_shown_as_unknown_with_the_error_s_code_and_the_session_is_still_listed()
    {
        var one = new SessionInfoBody(Session, new WorkspaceId(1), "active", false, Run: SessionRunStates.Running, Goal: "stalled");

        string? reason = await GoalStates.StallReasonAsync((_, _) => throw new HostCallException("AG1-JRN-004", "The goal's record could not be read."), one, Ct);

        Assert.Equal("unknown", GoalStates.State(one, reason));
        Assert.Equal("ses_00000000000000000000000000000005  active     (no prompt yet)  a turn is running  goal unknown: its state could not be read (AG1-JRN-004)", SessionCommands.Line(one, reason));
        Cli.Json.JsonDocuments.GoalState goal = Cli.Json.JsonMapping.Session(one, reason).Goal!;
        Assert.Equal(("stalled", "unknown", (string?)null), (goal.Phase, goal.State, goal.StallReason));
    }

    private static IReadOnlyList<Contracts.Model.ModelEvent> Look(int number) => ModelScript.Call((string.Create(System.Globalization.CultureInfo.InvariantCulture, $"l{number}"), "ls", string.Create(System.Globalization.CultureInfo.InvariantCulture, $$"""{"path":"look{{number}}"}""")));
}
