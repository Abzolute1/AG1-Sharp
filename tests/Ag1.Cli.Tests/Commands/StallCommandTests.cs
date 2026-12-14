using Ag1.Cli.Tests.Support;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Cli.Tests.Commands;

/// <summary>
/// <c>ag1s goal resume &lt;session&gt;</c> and <c>ag1s budget resolve &lt;session&gt;</c> (design spec P4.4
/// contracts 11 and 12; plan revision 47, B9, B10): each answers the question it raises, here from the offline
/// script, and says what it found when there is nothing to answer.
/// </summary>
public sealed class StallCommandTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A call that changes nothing, each its own, which makes its turn one that counts towards a stall (audit 2026-12-02 G10).</summary>
    private static IReadOnlyList<Contracts.Model.ModelEvent> Look(int number) => ModelScript.Call((string.Create(System.Globalization.CultureInfo.InvariantCulture, $"l{number}"), "ls", string.Create(System.Globalization.CultureInfo.InvariantCulture, $$"""{"path":"look{{number}}"}""")));

    [Fact]
    public async Task Goal_resume_answers_its_question_and_budget_resolve_says_when_there_is_nothing_to_review()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CreateSessionAsync(
            (await bench.Grants.ListAsync(Ct))[0].WorkspaceId,
            HostBench.Script(Look(1), ModelScript.Say("One."), Look(2), ModelScript.Say("Two."), Look(3), ModelScript.Say("Three.")));
        // The harness carries the goal through its three turns by itself (plan revision 171); the third unchanged one stalls it.
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes"));
        string answers = Path.Combine(bench.NewDirectory("inputs"), "a.txt");
        await File.WriteAllTextAsync(answers, "approve\n", Ct);
        var resume = new ScriptedTerminal { IsInteractive = true };
        var resolve = new ScriptedTerminal { IsInteractive = true };

        int resolved = await RunTests.AgAsync(bench, resolve, offline: true, "budget", "resolve", session.SessionId.ToString(), "--approve-script", answers);
        int resumed = await RunTests.AgAsync(bench, resume, offline: true, "goal", "resume", session.SessionId.ToString(), "--approve-script", answers);

        GoalStarted goal = Assert.Single((await bench.EventsAsync()).OfType<GoalStarted>());
        Assert.Equal(ExitCodes.Success, resumed);
        Assert.NotEqual(ExitCodes.Success, resolved);
        Assert.Contains($"resumed goal {goal.GoalId} of {session.SessionId}: the Host carries it on in the background", resume.Output, StringComparison.Ordinal);
        Assert.Contains("has no unresolved reservation to review", string.Join('\n', resolve.Errors), StringComparison.Ordinal);
        Assert.Single((await bench.EventsAsync()).OfType<GoalResumed>());
    }
}
