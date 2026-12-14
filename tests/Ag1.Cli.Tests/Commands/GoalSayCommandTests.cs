using Ag1.Cli.Commands;
using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// The owner's message to a goal from the command line (2026-12-11): <c>ag1s goal say</c> is the owner's, refuses an empty message as
/// <c>session send</c> does, and passes on the Host's refusal, which names the command that gives it; <c>ag1s goal resume --say</c> makes
/// the message the resumed goal's first turn and says which turn took it; and <c>session send</c>'s refusals at a goal name <c>goal say</c>.
/// </summary>
public sealed class GoalSayCommandTests
{
    private const string Words = "Use the blue folder for the notes.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Goal_say_is_the_owners_refuses_an_empty_message_and_says_what_gives_it_and_resume_with_say_makes_it_the_first_turn()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        // Three bare answers leave the goal at work and nothing carries it on; after the resume, the message's turn and three more.
        SessionInfoBody session = await owner.CreateSessionAsync(
            (await bench.Grants.ListAsync(Ct))[0].WorkspaceId,
            HostBench.Script(ModelScript.Say("One."), ModelScript.Say("Two."), ModelScript.Say("Three."), ModelScript.Say("Blue it is."), ModelScript.Say("Four."), ModelScript.Say("Five."), ModelScript.Say("Six.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", Budgets: new GoalBudgetBody()));
        string id = session.SessionId.ToString();
        string answers = Path.Combine(bench.NewDirectory("inputs"), "a.txt");
        await File.WriteAllTextAsync(answers, "approve\n", Ct);
        var redirected = new ScriptedTerminal { IsInteractive = false };
        var empty = new ScriptedTerminal { IsInteractive = true };
        var idle = new ScriptedTerminal { IsInteractive = true };
        var resume = new ScriptedTerminal { IsInteractive = true };

        int notOwner = await RunTests.AgAsync(bench, redirected, offline: true, "goal", "say", id, Words);
        int nothing = await RunTests.AgAsync(bench, empty, offline: true, "goal", "say", id, "  ");
        int refused = await RunTests.AgAsync(bench, idle, offline: true, "goal", "say", id, Words);
        await owner.CallAsync<GoalResumeBody, GoalResumeResultBody>(UiMethods.GoalPause, new GoalResumeBody(session.SessionId));
        int resumed = await RunTests.AgAsync(bench, resume, offline: true, "goal", "resume", id, "--say", Words, "--approve-script", answers);

        Assert.Equal((ExitCodes.BlockedOnApproval, ExitCodes.Usage, ExitCodes.Failure, ExitCodes.Success), (notOwner, nothing, refused, resumed));
        Assert.Contains("a message to a goal is the owner's", string.Join('\n', redirected.Errors), StringComparison.Ordinal);
        Assert.Contains("the message is empty; there is nothing to send", empty.Errors[0], StringComparison.Ordinal);
        string why = string.Join('\n', idle.Errors);
        Assert.Contains("so the message was not given", why, StringComparison.Ordinal);
        Assert.Contains($"'ag1s goal continue {id} --say \"{Words}\"'", why, StringComparison.Ordinal);

        TurnStarted first = (await bench.EventsAsync()).OfType<TurnStarted>().ElementAt(3);
        Assert.Null(first.GoalTurn);
        Assert.Contains($"given to the model, turn {first.TurnId} starts with your message", resume.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "executing", "has a turn of its goal running. To give the goal a message, use 'ag1s goal say")]
    [InlineData(null, "executing", "has an active goal (executing); a message of its own goes in once it has ended. To give the goal a message, use 'ag1s goal say")]
    [InlineData(null, "stalled", "has an active goal (stalled); a message of its own goes in once it has ended. To give the goal a message, use 'ag1s goal say")]
    [InlineData(true, "completed", "has a turn running. Wait for it to end")]
    public void Session_sends_refusals_at_a_goal_name_goal_say_and_a_busy_session_without_one_does_not(bool? busy, string goal, string refused)
    {
        SessionId session = SessionId.Parse("ses_00000000000000000000000000000005");
        var info = new SessionInfoBody(session, new WorkspaceId(UInt128.One), "active", false, Busy: busy, Goal: goal);

        string said = SessionSend.Refusal(session, info)!;

        Assert.Contains($"session {session} {refused}", said, StringComparison.Ordinal);
        Assert.Equal(!string.Equals(goal, "completed", StringComparison.Ordinal), said.Contains($"'ag1s goal say {session} \"<text>\"'", StringComparison.Ordinal));
    }
}
