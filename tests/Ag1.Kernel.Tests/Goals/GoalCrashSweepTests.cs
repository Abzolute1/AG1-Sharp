using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Context.Properties;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Reviewing.ReviewGreet;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.ReviewBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// <c>ag1s goal continue</c> after the Host dies at every point of a goal's life (break-it pass, 2026-12-11), not at points picked by hand:
/// at every append of a goal that writes a file and runs its verifier, which covers working a step and the time between a verifier's
/// start and its receipt; at every append of a rigorous goal's independent review, which covers the review child; and while a plan is
/// drafted, which is carried on drafting. Each time the journal verifies after the restart, the goal is carried on or the owner is told in plain words why it cannot
/// be, nothing is written twice, and nothing is recorded as done that was not.
/// </summary>
public sealed class GoalCrashSweepTests
{
    private const string Write = """{"path":"out.txt","content":"new\n","expectedSha256":"absent"}""";
    private const string Check = """{"kind":"test","verifier":"node"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_goal_that_writes_and_runs_its_verifier_is_carried_on_after_the_Host_dies_at_any_append()
    {
        string broken = await SweepAsync(WorkBenchAsync, static session => session.StartGoalAsync(new GoalSpec("Write the file and run the tests", [], GoalMode.Direct), Ct), static events => events.Any(static one => one is VerificationRecorded));
        Assert.True(broken.Length == 0, broken);
    }

    [Fact]
    public async Task A_rigorous_goal_is_carried_on_after_the_Host_dies_at_any_append_of_its_review()
    {
        string broken = await SweepAsync(ReviewBenchAsync, static session => session.StartGoalAsync(Goal, Ct), static events => events.Any(static one => one is SubagentSpawned));
        Assert.True(broken.Length == 0, broken);
    }

    [Fact]
    public async Task A_goal_whose_plan_was_being_drafted_is_carried_on_drafting_after_the_Host_dies()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { ContinueGoals = true };
        await AutonomousAsync(bench, new ReactiveModel([.. Enumerable.Repeat<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>(_ => Call("ls", """{"path":"."}"""), 30)]), "node.exe");

        // The Host dies once the planning turn's first model request is journaled, while the model drafts.
        bool dead = false;
        bench.WrapWriter = writer => new Executor.KeptOutputTests.DyingWriter(writer, () => dead, batch => dead |= batch.Events.Any(static one => string.Equals(one.Type, EventTypes.TurnModelRequested, StringComparison.Ordinal)));
        SessionActor session = await bench.StartSessionAsync();
        SessionId id = session.SessionId;
        await Assert.ThrowsAnyAsync<Exception>(() => session.StartGoalAsync(new GoalSpec("Plan the change", [], GoalMode.PlanFirst), Ct));
        Assert.True(dead);

        bench.WrapWriter = static writer => writer;
        await bench.CrashAndRestartAsync();
        Assert.True(bench.Journal.Verify().IsValid);
        SessionActor reopened = await bench.OpenSessionAsync(id);
        await ResumedAsync(reopened);

        // A goal that drafts its plan is carried on as it drafts (plan-first slice 5): the harness's turn goes on with it, read-only.
        await reopened.ContinueGoalAsync(Ct);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(id);
        Assert.True(bench.Journal.Verify().IsValid);
        Assert.Contains(events.OfType<TurnStarted>(), static started => started.GoalTurn is not null);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => call.Tool is "write" or "edit" or "shell");
        Assert.Contains((await bench.EventsAsync(id)).OfType<GoalStarted>(), static started => started.Mode == GoalMode.PlanFirst);
    }

    private static async Task ResumedAsync(SessionActor session)
    {
        if ((await session.DescribeAsync()).State == SessionState.Suspended)
        {
            await session.ResumeAsync(Ct);
        }
    }

    /// <summary>Breaks the run at every append, restarts, and carries the goal on; what went wrong, or empty.</summary>
    private static async Task<string> SweepAsync(Func<Task<KernelBench>> create, Func<SessionActor, Task> start, Func<IReadOnlyList<EventPayload>, bool> reached)
    {
        int points;
        await using (KernelBench clean = await create())
        {
            int appends = 0;
            clean.WrapWriter = writer => new InterceptingWriter(writer, _ =>
            {
                appends++;
                return Task.CompletedTask;
            });
            SessionActor session = await clean.StartSessionAsync();
            await start(session);
            points = appends;
            Assert.True(reached(await clean.EventsAsync(session.SessionId)), "the clean run did not reach the point the sweep is for");
        }

        var broken = new List<string>();
        for (int failAt = 1; failAt <= points; failAt++)
        {
            string why = await DiesAtAsync(create, start, failAt);
            if (why.Length > 0)
            {
                broken.Add($"append {failAt} of {points}: {why}");
            }
        }

        return string.Join('\n', broken);
    }

    private static async Task<string> DiesAtAsync(Func<Task<KernelBench>> create, Func<SessionActor, Task> start, int failAt)
    {
        await using KernelBench bench = await create();
        var state = new CompactionCrashTests.FailingWriter.State(failAt);
        bench.WrapWriter = writer => new CompactionCrashTests.FailingWriter(writer, state, static _ => { });
        SessionActor session;
        try
        {
            session = await bench.StartSessionAsync();
        }
        catch (Exception died) when (died is not OperationCanceledException)
        {
            return string.Empty;
        }

        SessionId id = session.SessionId;
        try
        {
            await start(session);
        }
        catch (Exception died) when (died is not OperationCanceledException)
        {
            // Dead from the failed append on; recovery follows.
        }

        bench.WrapWriter = static writer => writer;
        await bench.CrashAndRestartAsync();
        if (bench.Journal.Verify() is { IsValid: false } invalid)
        {
            return "the journal does not verify after the crash: " + invalid.Detail;
        }

        SessionActor reopened = await bench.OpenSessionAsync(id);
        try
        {
            await ResumedAsync(reopened);
            await reopened.ContinueGoalAsync(Ct);
        }
        catch (Ag1Exception refused) when (refused.Code == ErrorCodes.GoalPhaseInvalid)
        {
            // No goal at work: it had not started, or it had ended. The owner is told so; that is not a failure.
            if (!(await bench.EventsAsync(id)).Any(static one => one is GoalStarted) || refused.Message.Length == 0)
            {
                return string.Empty;
            }
        }
        catch (Exception failed) when (failed is not OperationCanceledException)
        {
            return $"goal continue threw {failed.GetType().Name}: {failed.Message}";
        }

        if (bench.Journal.Verify() is { IsValid: false } after)
        {
            return "the journal does not verify after goal continue: " + after.Detail;
        }

        int writes = bench.Tools.ToolCalls.Count(static call => call.Tool is "write" && !KernelBench.IsPreview(call));
        return writes > 1 ? $"the file was written {writes} times" : string.Empty;
    }

    /// <summary>A goal's work: write a file, run the test verifier, then nothing more to do.</summary>
    private static async Task<KernelBench> WorkBenchAsync()
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.Options = bench.Options with { ContinueGoals = true };
        await AutonomousAsync(bench, new ReactiveModel([.. Enumerable.Repeat<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>(Work, 60)]), "npm.cmd");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe")] };
        bench.Tools.Files["package.json"] = """{"name":"calc","scripts":{"test":"node --test"}}""";
        bench.Tools.On("check", static call => ScriptedToolHost.RunAsync(call, "# pass 3\n# fail 0\n", exitCode: 0));
        return bench;
    }

    private static IReadOnlyList<ModelEvent> Work(IReadOnlyList<ModelRequest> requests)
    {
        string[] called = Called(requests[^1]);
        return !called.Contains("write", StringComparer.Ordinal) ? Call("write", Write)
            : !called.Contains("check", StringComparer.Ordinal) ? Call("check", Check)
            : ModelScript.Say("Done.");
    }

    /// <summary>A rigorous goal's review: the session asks for it; the reviewer runs both commands and gives its verdict.</summary>
    private static async Task<KernelBench> ReviewBenchAsync()
    {
        var model = new ReactiveModel([.. Enumerable.Repeat<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>(Review, 80)]);
        KernelBench bench = await CreateAsync(model);
        bench.Options = bench.Options with { ContinueGoals = true };
        bench.Tools.Files["lib/greet.js"] = Module;
        bench.Tools.On("shell", static call => ScriptedToolHost.RunAsync(call, call.Text("command")!.Contains("shout", StringComparison.Ordinal) ? "HELLO, ADA!\n" : "Hello, Ada!\n", exitCode: 0));
        return bench;
    }

    private static IReadOnlyList<ModelEvent> Review(IReadOnlyList<ModelRequest> requests)
    {
        ModelRequest request = requests[^1];
        string[] called = Called(request);
        if (request.Tools.Any(static tool => tool.Name is "verdict"))
        {
            int commands = called.Count(static name => name is "shell");
            return commands == 0 ? RunGreet() : commands == 1 ? RunShout() : called.Contains("verdict", StringComparer.Ordinal) ? ModelScript.Say("Done.") : Verdict([], [.. EnoughChecked, ShoutChecked]);
        }

        return called.Contains("check", StringComparer.Ordinal) ? ModelScript.Say("Reviewed.") : AskForReview();
    }

    private static string[] Called(ModelRequest request) =>
        [.. request.Messages.OfType<AssistantMessage>().SelectMany(static answer => answer.Blocks.OfType<ToolCallBlock>()).Select(static call => call.Name)];
}
