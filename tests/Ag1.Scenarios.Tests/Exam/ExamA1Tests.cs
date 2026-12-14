using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Memory;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Scenarios.Tests.Exam;

/// <summary>
/// §11's EX-A1 (design notes H13): one goal over three simulated days and three Host restarts. On the first
/// day the model records a decision in the workspace's memory, citing <c>src/Calc.cs</c> as it is, and closes an episode with the
/// result it found. The Host stops overnight; on the second day the resumed session retrieves the decision from memory and the
/// result from the episode, and both stand in the context of its next request. Overnight a person changes the cited file; on the
/// third day the decision is shown marked stale in the request before the model touches that file, and the goal ends
/// <c>Completed</c> after a third restart in the middle of a check.
/// </summary>
/// <remarks>
/// The days are whole calendar days: the goal starts at 09:00 on the first and completes at about 09:00 on the third, 48 hours later,
/// past the 40 hours a goal's wall-clock budget may have (ten times the 4-hour default; P4.4 contract 11). Since the plan departure of
/// 2026-12-03 (delegated) that budget counts only the time the Host runs and the session is at work, so the nights the Host is
/// stopped and the time between turns are not spent; the bound and the 15 % kept for verification stay. Before it, the budget counted
/// every hour from the goal's start: this test then started at 22:00 and ended 32 hours later, and a goal over three whole days stopped
/// <c>Stalled(BudgetExhausted)</c>.
/// </remarks>
public sealed class ExamA1Tests
{
    private const string Decision = "Decision: Calc.Add must add its two arguments; keep its signature, the tests call it.";
    private const string Result = "CalcTests fail: Add(2, 3) returns -1 because Add subtracts.";

    /// <summary>The fixture's source as a teammate left it overnight: a comment added, the defect still there.</summary>
    private const string Edited = "namespace App;\n\n// Reviewed on day two: Add still needs the fix.\npublic static class Calc\n{\n    public static int Add(int a, int b) => a - b;\n}\n";

    private static readonly TimeSpan FirstMorning = TimeSpan.FromHours(9);
    private static readonly TimeSpan Overnight = TimeSpan.FromHours(24);
    private static readonly TimeSpan SecondNight = TimeSpan.FromHours(24);
    private static readonly GoalBudgets Largest = new(20_000_000, 144_000_000, 5_000, 3_000);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_goal_over_three_days_and_three_restarts_recalls_its_decision_and_episode_and_marks_the_changed_source_stale_before_use()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        FixtureWorkspace.Load(bench.Tools);
        ReactiveModel model = Script(ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(bench.Tools.Files["tests/CalcTests.cs"])));
        bench.Options = bench.Options with { Context = ScenarioWindow.Options };
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Presenter.Approve();
        var killed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int checks = 0;
        bench.Tools.On("check", async call =>
        {
            if (Interlocked.Increment(ref checks) == 1)
            {
                // The third restart: the Host dies while the first check of day three runs.
                killed.TrySetResult();
                await Waiting.UntilCancelledAsync(call.Cancellation);
                throw new OperationCanceledException(call.Cancellation);
            }

            return await ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0);
        });

        // Day one, from 09:00, with what was once the largest wall-clock budget a goal could have (40 hours; row D-P8-115 lifted it).
        bench.Journal.Clock.Advance(FirstMorning);
        DateTimeOffset started = bench.Journal.Clock.GetUtcNow();
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(new GoalSpec("Make Calc.Add add, so that the tests pass", [], GoalMode.Direct, Budgets: Largest), Ct);
        int dayOne = model.Requests.Count;

        // First restart, overnight; day two at 09:00.
        session = await RestartAsync(bench, session, Overnight);
        await session.PromptAsync("Good morning; continue the goal.", Ct);
        int dayTwo = model.Requests.Count;

        // Overnight a person edits the cited file. Second restart; day three at 09:00.
        bench.Tools.Files["src/Calc.cs"] = Edited;
        session = await RestartAsync(bench, session, SecondNight);
        Task interrupted = session.PromptAsync("Good morning; continue the goal.", Ct);
        await killed.Task.WaitAsync(Ct);

        // Third restart, in the middle of the check.
        await bench.CrashAndRestartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => interrupted);
        session = await bench.OpenSessionAsync(session.SessionId);
        await session.ResumeAsync(Ct);
        await session.PromptAsync("The Host restarted; continue the goal.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<GoalStarted>());
        Assert.Single(events.OfType<GoalCompleted>());
        Assert.Empty(events.OfType<GoalStalled>());
        Assert.Empty(events.OfType<OpDenied>());
        Assert.True(bench.Journal.Clock.GetUtcNow().Date - started.Date == TimeSpan.FromDays(2), "the goal does not span three calendar days");
        Assert.True(bench.Journal.Clock.GetUtcNow() - started > TimeSpan.FromMilliseconds(Largest.WallClockMs), "the goal does not outlast its wall-clock budget");
        Assert.Contains("a + b", bench.Tools.Files["src/Calc.cs"], StringComparison.Ordinal);
        Assert.True(bench.Journal.Verify().IsValid);
        AssertRecalledAndMarked(model, dayOne, dayTwo);
    }

    /// <summary>
    /// Day two: the decision came back from memory and the result from the episode, each in the context of the next request.
    /// While the cited file was as cited, the decision was shown plain; from day three it is marked, before anything uses it.
    /// </summary>
    private static void AssertRecalledAndMarked(ReactiveModel model, int dayOne, int dayTwo)
    {
        Assert.Equal(dayOne + 3, dayTwo);
        Assert.Contains(Decision, LastResult(model.Requests[dayOne + 1]), StringComparison.Ordinal);
        Assert.Contains(Result, LastResult(model.Requests[dayOne + 2]), StringComparison.Ordinal);
        Assert.All(model.Requests.Take(dayTwo).Skip(2), static request => Assert.Contains(MemoryLines(request), static line => line.EndsWith(Decision, StringComparison.Ordinal) && !line.StartsWith(MemoryInjection.Doubtful, StringComparison.Ordinal)));
        Assert.Contains(MemoryLines(model.Requests[dayTwo]), static line => line.StartsWith(MemoryInjection.Doubtful, StringComparison.Ordinal) && line.EndsWith(Decision, StringComparison.Ordinal));
        Assert.DoesNotContain(model.Requests.Take(dayTwo + 1).SelectMany(static request => request.Messages.OfType<ToolResultMessage>()), static result => result.Content.Contains("a + b", StringComparison.Ordinal));
    }

    /// <summary>The model's answers over the three days, made from the requests where an id or a digest is needed.</summary>
    private static ReactiveModel Script(string testsSha)
    {
        string calcSha = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(Fix.Broken));
        string editedSha = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(Edited));
        return new ReactiveModel(
            // Day one: the goal's first turn reads, decides, and closes an episode with what it found.
            _ => Call("read", """{"path":"src/Calc.cs"}"""),
            _ => Call("memory", $$"""{"op":"add","scope":"workspace","kind":"decision","text":"{{Decision}}","sources":["file:src/Calc.cs@sha256:{{calcSha}}"]}"""),
            _ => Call("episode", """{"op":"open","title":"Why the Calc tests fail"}"""),
            _ => Call("episode", $$"""{"op":"close","outcome":"partial","claims":[{"kind":"result","statement":"{{Result}}","sources":["file:tests/CalcTests.cs@sha256:{{testsSha}}"]}]}"""),
            _ => ModelScript.Say("Found the cause; the fix follows tomorrow."),

            // Day two, after the first restart: the decision from memory and the result from the episode.
            _ => Call("memory", """{"op":"list","scope":"workspace"}"""),
            _ => Call("episode", """{"op":"search","query":"Calc tests fail"}"""),
            _ => ModelScript.Say("Recalled the decision and the cause."),

            // Day three, after the second restart: the file the decision cites changed overnight; it is read again first.
            _ => Call("read", """{"path":"src/Calc.cs"}"""),
            _ => Call("write", "{\"path\":\"src/Calc.cs\",\"content\":\"namespace App;\\n\\npublic static class Calc\\n{\\n    public static int Add(int a, int b) => a + b;\\n}\\n\",\"expectedSha256\":\"" + editedSha + "\"}"),
            _ => Check("build"),

            // After the third restart, in the middle of that check.
            _ => Check("build"),
            _ => Check("test"),
            requests => Complete(Receipts(requests)),
            _ => ModelScript.Say("Done: Add adds, as decided on day one."));
    }

    /// <summary>Stops the Host as a crash would, lets <paramref name="night"/> pass, and resumes the session on a new Host.</summary>
    private static async Task<SessionActor> RestartAsync(KernelBench bench, SessionActor session, TimeSpan night)
    {
        await bench.CrashAndRestartAsync();
        bench.Journal.Clock.Advance(night);
        SessionActor resumed = await bench.OpenSessionAsync(session.SessionId);
        await resumed.ResumeAsync(Ct);
        return resumed;
    }

    /// <summary>The last tool result of a request, as the model read it.</summary>
    private static string LastResult(ModelRequest request) => request.Messages.OfType<ToolResultMessage>().Last().Content;

    /// <summary>The lines of the tail's memory section of a request; none when it shows no memory.</summary>
    private static string[] MemoryLines(ModelRequest request)
    {
        string tail = request.Messages.OfType<TailMessage>().Last().Text;
        int start = tail.IndexOf("<memory>\n", StringComparison.Ordinal);
        return start < 0 ? [] : tail[(start + "<memory>\n".Length)..tail.IndexOf("\n</memory>", start, StringComparison.Ordinal)].Split('\n');
    }
}
