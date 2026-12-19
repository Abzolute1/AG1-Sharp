using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s goal review &lt;session&gt; accept|return</c> (design spec P4.4 contract 10; plan revision 46,
/// design notes R8): the command answers the question it raises, from the offline script
/// here, and only the two answers are taken.
/// </summary>
public sealed class GoalReviewCommandTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ending_the_console_keeps_a_reviewable_goal_open_for_the_owner()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        string inputs = bench.NewDirectory("inputs");
        string transcript = Path.Combine(inputs, "t.jsonl");
        await File.WriteAllTextAsync(transcript, HostBench.Script(
            ModelScript.Call(("c1", "complete", """{"summary":"Tidied.","evidence":[]}""")), ModelScript.Say("Waiting.")), Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };

        int exit = await RunTests.AgAsync(bench, terminal, offline: true,
            "run", "--workspace", root, "--goal", "Tidy the notes", "--no-plan-offer", "--transcript", transcript);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Empty((await bench.EventsAsync()).OfType<SessionClosed>());
        TestClient owner = await bench.ConnectAsync();
        SessionListBody list = await owner.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody());
        SessionInfoBody session = Assert.Single(list.Sessions);
        Assert.Equal("reviewRequired", session.Goal);
        Assert.Contains(terminal.Errors, line => line.Contains($"ag1s goal review {session.SessionId}", StringComparison.Ordinal));

        string answers = Path.Combine(inputs, "a.txt");
        await File.WriteAllTextAsync(answers, "approve\n", Ct);
        int reviewed = await RunTests.AgAsync(bench, terminal, offline: true,
            "goal", "review", session.SessionId.ToString(), "accept", "--approve-script", answers);
        Assert.Equal(ExitCodes.Success, reviewed);
        Assert.Single((await bench.EventsAsync()).OfType<GoalReviewAccepted>());
    }

    [Fact]
    public async Task Goal_review_answers_the_question_it_raises_and_takes_only_accept_or_return()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CreateSessionAsync(
            (await bench.Grants.ListAsync(Ct))[0].WorkspaceId,
            HostBench.Script(ModelScript.Call(("c1", "complete", """{"summary":"Tidied.","evidence":[]}""")), ModelScript.Say("Waiting.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes"));
        string answers = Path.Combine(bench.NewDirectory("inputs"), "a.txt");
        await File.WriteAllTextAsync(answers, "approve\n", Ct);
        var terminal = new ScriptedTerminal { IsInteractive = true };
        var unknown = new ScriptedTerminal { IsInteractive = true };

        int refused = await RunTests.AgAsync(bench, unknown, offline: true, "goal", "review", session.SessionId.ToString(), "maybe");
        int exit = await RunTests.AgAsync(bench, terminal, offline: true, "goal", "review", session.SessionId.ToString(), "accept", "--approve-script", answers);

        Assert.Equal((ExitCodes.Usage, ExitCodes.Success), (refused, exit));
        GoalStarted goal = Assert.Single((await bench.EventsAsync()).OfType<GoalStarted>());
        Assert.Contains($"accepted goal {goal.GoalId} of {session.SessionId}: it is completed\n", terminal.Output, StringComparison.Ordinal);
        Assert.Single((await bench.EventsAsync()).OfType<GoalReviewAccepted>());
        Assert.Empty(owner.ControlQuestions);
    }
}
