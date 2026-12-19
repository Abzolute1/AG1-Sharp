using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The repetition guard (design spec P4.4 contract 12; plan revision 47, design notes
/// B12 to B15, R8 to R12): a call of a goal seen twice with the same arguments, target and result within 120 s is
/// refused a third time; a second refusal stalls the goal; a change of the target, or of the workspace for a call with
/// no file, lets the call run again; a successful change of a file clears what was seen of it; the guard is the
/// journal's, so it survives a restart; a session without a goal has none.
/// </summary>
public sealed class RepetitionGuardTests
{
    private const string ReadNotes = """{"path":"notes.md"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GoalSpec Goal => new("Tidy the notes", [], GoalMode.Direct);

    [Fact]
    public async Task A_read_seen_twice_unchanged_is_refused_a_third_time_and_runs_again_once_its_file_changed()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ =>
            {
                bench.Tools.Files["notes.md"] = "# Notes, edited\n";
                return Call("read", ReadNotes);
            },
            _ => ModelScript.Say("Read."));
        await ConfigureAsync(bench, model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GuardObserved[] observed = [.. events.OfType<GuardObserved>()];
        GuardBlocked blocked = Assert.Single(events.OfType<GuardBlocked>());
        Assert.Equal(3, observed.Length);
        Assert.Equal((observed[0].Tool, observed[0].ArgsDigest, observed[0].TargetRevision), (blocked.Tool, blocked.ArgsDigest, blocked.TargetRevision));
        Assert.NotEqual(observed[0].TargetRevision, observed[2].TargetRevision);
        OpProposed refused = Assert.Single(events.OfType<OpProposed>(), static proposed => string.Equals(proposed.Kind, "read.refused", StringComparison.Ordinal));
        Assert.Equal(ErrorCodes.RepetitionBlocked.Value, Assert.Single(events.OfType<OpFailed>(), failed => failed.OperationId == refused.OperationId).ErrorCode);
        Assert.Contains("This read call of 'notes.md' already ran twice with the same arguments, the same target and the same result in the last 120 s", Result(model, 3), StringComparison.Ordinal);
        Assert.Empty(events.OfType<GoalStalled>());

        // Each observation rides the batch of its call's outcome, after its settlement.
        foreach (GuardObserved one in observed)
        {
            int at = Index(events, payload => ReferenceEquals(payload, one));
            Assert.IsType<BudgetSettled>(events[at - 1]);
            Assert.IsType<OpSucceeded>(events[at - 2]);
        }
    }

    [Fact]
    public async Task A_second_block_stalls_the_goal_in_its_batch_and_ends_the_turn()
    {
        var model = new ReactiveModel(
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => ModelScript.Say("Never asked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await ConfigureAsync(bench, model);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(2, events.OfType<GuardBlocked>().Count());
        int stalled = Index(events, static payload => payload is GoalStalled);
        Assert.Same(events.OfType<GuardBlocked>().Last(), events[stalled - 1]);
        Assert.Equal(StallReason.Repetition, ((GoalStalled)events[stalled]).Reason);
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.GoalStalled), (result.Outcome, result.Error));
        Assert.Equal(4, model.Requests.Count);
    }

    [Fact]
    public async Task A_check_with_no_file_runs_again_after_a_change_and_a_successful_write_clears_what_was_seen_of_its_file()
    {
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>(
        [
            call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1),
            call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1),
            call => ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0),
        ]);
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("read", ReadNotes),
            _ => Call("write", """{"path":"notes.md","content":"fixed","expectedSha256":"absent"}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => ModelScript.Say("Fixed."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files.Remove("notes.md");
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<GuardBlocked>());
        Assert.Equal(3, events.OfType<VerificationRecorded>().Count());

        // The read of a path with no file ran, its target the workspace (R12).
        Assert.Single(events.OfType<OpProposed>(), static proposed => string.Equals(proposed.Kind, "read", StringComparison.Ordinal));
        Assert.DoesNotContain(events.OfType<OpProposed>(), static proposed => proposed.Kind.EndsWith(".refused", StringComparison.Ordinal));

        // The write created the file: nothing was seen of it as a file, so nothing is cleared (B15).
        Assert.Empty(events.OfType<GuardCleared>());
    }

    [Fact]
    public async Task A_call_that_failed_the_same_way_twice_is_refused_a_third_time()
    {
        var model = new ReactiveModel(
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => ModelScript.Say("Failed."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await ConfigureAsync(bench, model);
        bench.Tools.On("read", call => ValueTask.FromResult(ScriptedToolHost.Failed(call, ErrorCodes.PathIoFailed, "The disk is gone.")));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(2, events.OfType<GuardObserved>().Count());
        Assert.Single(events.OfType<GuardBlocked>());
        Assert.All(events.OfType<GuardObserved>(), observed => Assert.IsType<OpFailed>(events[Index(events, payload => ReferenceEquals(payload, observed)) - 2]));
    }

    [Fact]
    public async Task A_call_that_failed_differently_each_time_is_not_refused()
    {
        var model = new ReactiveModel(
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => ModelScript.Say("Failed."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await ConfigureAsync(bench, model);
        int failures = 0;
        bench.Tools.On("read", call => ValueTask.FromResult(ScriptedToolHost.Failed(call, ErrorCodes.PathIoFailed, $"Failure {++failures}.")));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(3, events.OfType<GuardObserved>().Count());
        Assert.Empty(events.OfType<GuardBlocked>());
    }

    [Fact]
    public async Task Two_test_failures_survive_time_and_restart_but_a_new_selection_or_changed_source_can_run()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("shell", """{"command":"npx playwright test --reporter=list","description":"Test once"}"""),
            _ => Call("shell", """{"command":"npx playwright test --reporter dot","description":"Run again"}"""),
            _ => ModelScript.Say("Looking at the failure."),
            _ => Call("shell", """{"command":"npx playwright test --reporter=line"}"""),
            _ => Call("shell", """{"command":"npx playwright test small.spec.ts"}"""),
            _ => ModelScript.Say("Narrowed."),
            _ => Call("shell", """{"command":"npx playwright test"}"""),
            _ => ModelScript.Say("Verified."));
        await ConfigureAsync(bench, model);
        int runs = 0;
        bench.Tools.On("shell", call => ScriptedToolHost.RunAsync(call, $"failure after {++runs} seconds\n", exitCode: 1));
        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(Goal, Ct);
        Assert.Equal(2, runs);
        bench.Journal.Clock.Advance(TimeSpan.FromMinutes(5));
        await bench.CrashAndRestartAsync();
        bench.ModelOverride = model;
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("Diagnose it.", Ct);
        Assert.Equal(3, runs);
        Assert.Contains("already failed twice", Result(model, 4), StringComparison.Ordinal);
        bench.Tools.Files["source.ts"] = "fixed";
        await reopened.PromptAsync("Verify the change.", Ct);
        Assert.Equal(4, runs);
        Assert.Equal(GuardObserved.TestFailure, (await bench.EventsAsync(session.SessionId)).OfType<GuardBlocked>().Single().Tool);
        Assert.True(bench.Journal.Verify().IsValid);
    }

    [Fact]
    public async Task The_same_call_with_different_results_is_never_blocked()
    {
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>(
        [
            call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1),
            call => ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0),
            call => ScriptedToolHost.RunAsync(call, "1 failed\n", exitCode: 1),
        ]);
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => ModelScript.Say("Flaky."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<GuardBlocked>());
        GuardObserved[] observed = [.. events.OfType<GuardObserved>()];
        Assert.Equal(3, observed.Length);
        Assert.Single(observed.Select(static one => one.TargetRevision).Distinct());
        Assert.NotEqual(observed[0].ResultDigest, observed[1].ResultDigest);
    }

    [Fact]
    public async Task A_successful_change_of_a_file_clears_what_was_seen_of_it_in_its_batch()
    {
        var model = new ReactiveModel(
            _ => Call("read", ReadNotes),
            _ => Call("write", "{\"path\":\"notes.md\",\"content\":\"changed\",\"expectedSha256\":\"" + ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("# Notes\n")) + "\"}"),
            _ => ModelScript.Say("Changed."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await ConfigureAsync(bench, model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GuardObserved read = events.OfType<GuardObserved>().First();
        GuardCleared cleared = Assert.Single(events.OfType<GuardCleared>());
        Assert.Equal(read.TargetRevision, cleared.TargetRevision);
        int at = Index(events, payload => ReferenceEquals(payload, cleared));
        Assert.Equal("write", Assert.IsType<GuardObserved>(events[at - 1]).Tool);
    }

    [Fact]
    public async Task What_was_seen_ages_out_after_120_seconds_and_survives_a_restart_and_a_session_without_a_goal_has_no_guard()
    {
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ =>
            {
                bench.Journal.Clock.Advance(TimeSpan.FromSeconds(121));
                return Call("read", ReadNotes);
            },
            _ => Call("read", ReadNotes),
            _ => ModelScript.Say("Aged."),
            _ => Call("read", ReadNotes),
            _ => ModelScript.Say("Blocked after the restart."),
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => ModelScript.Say("No goal."));
        await ConfigureAsync(bench, model);
        SessionActor session = await bench.StartSessionAsync();

        // Two reads, then two more after 121 s: the first two have aged out, so neither later read is blocked.
        await session.StartGoalAsync(Goal, Ct);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<GuardBlocked>());

        // After a restart the guard is rebuilt from the journal: the next read is the third within the window.
        await bench.CrashAndRestartAsync();
        bench.ModelOverride = model;
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("read it again", Ct);
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<GuardBlocked>());

        // A session without a goal: three reads run, and nothing is observed.
        SessionActor plain = await bench.StartSessionAsync();
        await plain.PromptAsync("read it three times", Ct);
        IReadOnlyList<EventPayload> unguarded = await bench.EventsAsync(plain.SessionId);
        Assert.Empty(unguarded.OfType<GuardObserved>());
        Assert.Equal(3, unguarded.OfType<OpSucceeded>().Count(succeeded => unguarded.OfType<OpProposed>().Any(proposed => proposed.OperationId == succeeded.OperationId && string.Equals(proposed.Kind, "read", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task A_block_that_aged_out_of_the_guard_s_window_does_not_count_toward_a_stall()
    {
        // Audit of 2026-12-02, G11: before it, two blocks anywhere in a goal's life stalled it.
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ =>
            {
                bench.Journal.Clock.Advance(TimeSpan.FromSeconds(121));
                return Call("read", ReadNotes);
            },
            _ => Call("read", ReadNotes),
            _ => Call("read", ReadNotes),
            _ => ModelScript.Say("Moved on."));
        await ConfigureAsync(bench, model);
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(2, events.OfType<GuardBlocked>().Count());
        Assert.Empty(events.OfType<GoalStalled>());
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
    }

    [Fact]
    public async Task Polling_a_quiet_job_is_a_status_read_and_never_blocked()
    {
        int answered = 0;
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ => Call("job", """{"action":"start","command":"npm run watch"}"""),
            requests => Call("job", "{\"action\":\"status\",\"jobId\":\"" + ReactiveModel.Ids(requests[^1], "job")[0] + "\"}"),
            requests => Call("job", "{\"action\":\"status\",\"jobId\":\"" + ReactiveModel.Ids(requests[1], "job")[0] + "\"}"),
            requests => Call("job", "{\"action\":\"status\",\"jobId\":\"" + ReactiveModel.Ids(requests[1], "job")[0] + "\"}"),
            requests => Call("job", "{\"action\":\"status\",\"jobId\":\"" + ReactiveModel.Ids(requests[1], "job")[0] + "\"}"),
            _ => ModelScript.Say("Still running."));
        await ConfigureAsync(bench, model);
        bench.Tools.On("job", call => new ValueTask<ToolHostResult>(Executor.JobCallTests.AnswerAsync(call, Math.Min(++answered, 2))));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(5, bench.Tools.ToolCalls.Count(static call => call.Tool is "job"));
        Assert.Empty(events.OfType<GuardBlocked>());
        Assert.True(RepetitionGuard.IsStatusRead("job", System.Text.Json.JsonDocument.Parse("""{"action":"status"}""").RootElement));
        Assert.False(RepetitionGuard.IsStatusRead("job", System.Text.Json.JsonDocument.Parse("""{"action":"start"}""").RootElement));
    }

    [Fact]
    public async Task The_calls_of_one_request_without_a_file_read_the_workspace_once()
    {
        // Audit G11: every call without a path walked the whole workspace for its target.
        int before = 0, during = 0;
        await using KernelBench bench = await KernelBench.CreateAsync();
        var model = new ReactiveModel(
            _ =>
            {
                before = bench.Tools.Revisions;
                return Testing.Models.ModelScript.Call(("g1", "grep", """{"pattern":"a"}"""), ("g2", "grep", """{"pattern":"b"}"""), ("g3", "grep", """{"pattern":"c"}"""));
            },
            _ =>
            {
                during = bench.Tools.Revisions - before;
                return ModelScript.Say("Searched.");
            });
        await ConfigureAsync(bench, model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        Assert.Equal(1, during);
        Assert.Equal(3, (await bench.EventsAsync(session.SessionId)).OfType<GuardObserved>().Count());
    }

    [Fact]
    public async Task A_call_refused_because_its_path_cannot_be_identified_meets_the_ladder_as_any_repeated_call_does()
    {
        // 2026-12-11: a goal made the same refused call 22 times in 75 requests and the guard never counted it, since the refusal came
        // before the count and its operation (read.refused) is not the call's kind.
        // A path the catalog takes but the tool host's handle refuses, as one through a junction out of the workspace.
        const string Outside = """{"path":"link/notes.md"}""";
        var model = new ReactiveModel(
            _ => Call("read", Outside),
            _ => Call("read", Outside),
            _ => Call("read", Outside),
            _ => Call("read", Outside),
            _ => ModelScript.Say("Never asked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await ConfigureAsync(bench, model);
        bench.Tools.On("identity", static call => ValueTask.FromResult(ScriptedToolHost.Failed(call, ErrorCodes.PathRefusedReparsePoint, "The path goes through a reparse point.")));
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        Assert.Contains("The identity of 'link/notes.md' could not be read", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains("The identity of 'link/notes.md' could not be read", Result(model, 2), StringComparison.Ordinal);
        Assert.Contains("This read call of 'link/notes.md' was already refused twice with the same arguments and the same answer in the last 120 s", Result(model, 3), StringComparison.Ordinal);
        Assert.Equal(4, model.Requests.Count);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(2, events.OfType<GuardObserved>().Count());
        Assert.Equal(2, events.OfType<GuardBlocked>().Count());
        Assert.Equal(StallReason.Repetition, Assert.Single(events.OfType<GoalStalled>()).Reason);
    }

    private static async Task ConfigureAsync(KernelBench bench, ReactiveModel model)
    {
        bench.ModelOverride = model;
        bench.Tools.Files["notes.md"] = "# Notes\n";
        await bench.SetModeAsync(SessionMode.Autonomous);
    }
}
