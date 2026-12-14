using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Subagents;

/// <summary>
/// <c>task</c> and its child (design spec P4.4 contract 14; plan revision 52, T1 to T12): the child is spawned on the
/// parent's stream and created on its own with both ids; it starts from the prompt and the parent's references, not
/// from the parent's conversation; an explore child runs every call in T1 and has only its profile's tools; its result
/// is an artifact of its own and a summary; it is checkpointed before every request and after every tool result; its
/// limits and three identical proposals stop it; under a goal its model requests are charged to the parent's goal.
/// </summary>
public sealed class SubagentTests
{
    private const string Secret = "the parent's own words, which no child sees";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_explore_child_reads_in_T1_from_references_and_returns_an_artifact_and_a_summary()
    {
        var model = new ReactiveModel(
            _ => Call("task", """{"profile":"explore","prompt":"Find what the notes say about the release."}"""),
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("shell", """{"command":"Get-Content notes.txt"}"""),
            _ => Call("write", """{"path":"evil.txt","content":"x","expectedSha256":"absent"}"""),
            _ => ModelScript.Say("The notes say the release is on Friday."),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "release: Friday\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync(Secret, Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        SubagentSpawned spawned = Assert.Single(events.OfType<SubagentSpawned>());
        // No limit of turns, time or tokens unless the parent gives turns (row D-P8-124).
        Assert.Equal((SubagentProfile.Explore, SubagentLimits.Of(null)), (spawned.Profile, spawned.Limits));
        SubagentCompleted completed = Assert.Single(events.OfType<SubagentCompleted>());
        Assert.Equal("The notes say the release is on Friday.", completed.Summary);
        Assert.True(events.OfType<SubagentCheckpointed>().Count() >= 3);
        IReadOnlyList<EventPayload> child = await bench.EventsAsync(spawned.ChildSessionId);
        SessionCreated created = Assert.IsType<SessionCreated>(child[0]);
        Assert.Equal((session.SessionId, spawned.SubagentId, (SessionMode?)null), (created.ParentSessionId, created.SubagentId, created.Mode));
        Assert.Contains(child.OfType<ArtifactRecorded>(), recorded => recorded.ArtifactId == completed.ResultArtifact);
        Assert.Equal(ContainmentTier.ReadOnly, Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "read").Tier);

        // Even a command, which an autonomous session runs in T2, runs read-only in an explore child (T3).
        Assert.Equal(ContainmentTier.ReadOnly, Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "shell").Tier);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => call.Tool is "write");
        Assert.Contains("is not a tool of this subagent", Result(model, 4), StringComparison.Ordinal);
        string childFirst = string.Concat(model.Requests[1].Messages.OfType<UserMessage>().Select(static message => message.Text));
        Assert.Contains("Find what the notes say about the release.", childFirst, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, string.Concat(model.Requests[1].Messages.Select(static message => message.ToString())), StringComparison.Ordinal);
        Assert.Contains("is on Friday", Result(model, 5), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_child_the_owner_stops_ends_at_once_as_cancelled_and_the_parent_turn_goes_on()
    {
        // C34: the session panel's stop, outside the mailbox the parent turn holds.
        SessionActor? session = null;
        bool stopped = false;
        var model = new ReactiveModel(
            _ => Call("task", """{"profile":"explore","prompt":"Read everything."}"""),
            _ =>
            {
                stopped = session!.StopChild(Assert.Single(session.RunningChildren));
                return Call("read", """{"path":"notes.txt"}""");
            },
            _ => ModelScript.Say("Carried on without it."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "release: Friday";
        session = await bench.StartSessionAsync();

        TurnResult turn = await session.PromptAsync("Find out.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.True(stopped);
        SubagentCancelled cancelled = Assert.Single(events.OfType<SubagentCancelled>());
        Assert.Equal(Assert.Single(events.OfType<SubagentSpawned>()).SubagentId, cancelled.SubagentId);
        Assert.Empty(events.OfType<SubagentFailed>());
        Assert.Empty(events.OfType<SubagentCompleted>());
        Assert.Contains("the owner stopped it", Result(model, 2), StringComparison.Ordinal);
        Assert.Equal((TurnOutcome.EndTurn, "Carried on without it."), (turn.Outcome, turn.FinalText));
        Assert.Empty(session.RunningChildren);
        Assert.False(session.StopChild(cancelled.SubagentId));
    }

    [Fact]
    public async Task A_child_past_its_turns_or_repeating_itself_ends_without_a_result_and_the_call_fails()
    {
        var model = new ReactiveModel(
            _ => Call("task", """{"profile":"explore","prompt":"Read the notes.","turns":1}"""),
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("task", """{"profile":"explore","prompt":"Read the notes again."}"""),
            _ => Call("ls", "{}"),
            _ => Call("ls", "{}"),
            _ => Call("ls", "{}"),
            _ => ModelScript.Say("Never."),
            _ => ModelScript.Say("Both failed."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "release: Friday\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("read", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        SubagentFailed[] failed = [.. events.OfType<SubagentFailed>()];
        Assert.Equal(2, failed.Length);
        Assert.Contains("limit of 1 turns", failed[0].Reason, StringComparison.Ordinal);
        Assert.StartsWith("repetition", failed[1].Reason, StringComparison.Ordinal);
        Assert.Equal(2, events.OfType<OpFailed>().Count(static outcome => string.Equals(outcome.ErrorCode, ErrorCodes.SubagentFailed.Value, StringComparison.Ordinal)));
        Assert.Empty(events.OfType<SubagentCompleted>());
    }

    [Fact]
    public async Task A_child_given_no_turns_runs_past_twelve_requests_five_minutes_and_200000_tokens_to_its_answer()
    {
        // Row D-P8-124 (the owner, 2026-12-05: "do they have a magical cap as well not allowing them to finish?"): a child is stopped by
        // nothing but its answer, its parent, the owner or an error. Each of its requests takes a minute of the fake clock and 30,100 tokens,
        // so its fifteen requests take fifteen minutes and 451,500 tokens.
        const int Looks = 14;
        KernelBench? held = null;
        IReadOnlyList<ModelEvent> Slow(IReadOnlyList<ModelEvent> answer)
        {
            held!.Journal.Clock.Advance(TimeSpan.FromMinutes(1));
            return [.. answer.Take(answer.Count - 1), new Usage(Input: 30_000, Output: 100), answer[^1]];
        }

        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>> { _ => Call("task", """{"profile":"explore","prompt":"Look everywhere."}""") };
        steps.AddRange(Enumerable.Range(1, Looks).Select(number => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(_ => Slow(Call("ls", "{\"path\":\"look" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"}")))));
        steps.Add(_ => Slow(ModelScript.Say("Found it after a long look.")));
        steps.Add(_ => ModelScript.Say("Done."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        held = bench;
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();
        DateTimeOffset started = bench.Journal.Clock.GetUtcNow();

        TurnResult turn = await session.PromptAsync("Find it.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<SubagentFailed>());
        Assert.Equal("Found it after a long look.", Assert.Single(events.OfType<SubagentCompleted>()).Summary);
        Assert.Equal(Looks + 1, events.OfType<SubagentCheckpointed>().Max(static checkpoint => checkpoint.Turn));
        Assert.True(bench.Journal.Clock.GetUtcNow() - started >= TimeSpan.FromMinutes(Looks + 1));
        Assert.Equal((TurnOutcome.EndTurn, "Done."), (turn.Outcome, turn.FinalText));
    }

    [Fact]
    public async Task A_resumption_that_names_no_interrupted_child_of_the_session_is_refused_before_anything_runs()
    {
        var model = new ReactiveModel(
            _ => Call("task", """{"profile":"explore","prompt":"Go on.","resumeFrom":"sub_0123456789abcdef0123456789abcdef"}"""),
            _ => Call("task", """{"profile":"explore","prompt":"Say done."}"""),
            _ => ModelScript.Say("done"),
            requests => Call("task", "{\"profile\":\"explore\",\"prompt\":\"Again.\",\"resumeFrom\":\"" + System.Text.RegularExpressions.Regex.Match(requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, "sub_[0-9a-f]{32}", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Value + "\"}"),
            _ => ModelScript.Say("Neither."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("continue", Ct);

        // Neither a subagent nobody spawned nor one that completed is resumed.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<SubagentSpawned>());
        Assert.Single(events.OfType<SubagentRunning>());
        Assert.Contains("which is no interrupted subagent of this session", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains("which is no interrupted subagent of this session", Result(model, 4), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Under_a_goal_each_of_the_childs_model_requests_is_reserved_and_settled_on_the_parents_goal()
    {
        var model = new ReactiveModel(
            _ => Call("task", """{"profile":"explore","prompt":"Read the notes."}"""),
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => ModelScript.Say("Friday."),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["notes.txt"] = "release: Friday\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new Kernel.Goals.GoalSpec("Learn the release day", [], GoalMode.Direct), Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        TurnStarted turn = Assert.Single(events.OfType<TurnStarted>());
        BudgetReserved[] requests = [.. events.OfType<BudgetReserved>().Where(static reserved => reserved.Kind == BudgetKind.ModelRequest)];
        Assert.Equal(4, requests.Length);
        Assert.All(requests, reserved => Assert.Equal(turn.TurnId, reserved.TurnId));
        Assert.All(requests, reserved => Assert.Contains(events.OfType<BudgetSettled>(), settled => settled.ReservationId == reserved.ReservationId));
        Assert.Single(events.OfType<SubagentCompleted>());
    }

    [Fact]
    public async Task A_child_interrupted_by_a_crash_is_suspended_and_resumed_with_its_history_and_nothing_runs_twice()
    {
        string resume = string.Empty;
        var model = new ReactiveModel(
            _ => Call("task", """{"profile":"explore","prompt":"Read the notes."}"""),
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("task", "{\"profile\":\"explore\",\"prompt\":\"Read the notes, again.\",\"resumeFrom\":\"" + resume + "\"}"),
            _ => ModelScript.Say("Friday, as far as I found."),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Tools.On("read", async call =>
        {
            reached.TrySetResult();
            await Ag1.Testing.Waiting.UntilCancelledAsync(call.Cancellation);
            throw new OperationCanceledException(call.Cancellation);
        });
        SessionActor session = await bench.StartSessionAsync();
        Task<Kernel.Turns.TurnResult> interrupted = session.PromptAsync("read", Ct);
        await reached.Task.WaitAsync(Ct);

        await bench.CrashAndRestartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => interrupted);
        SubagentSpawned spawned = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<SubagentSpawned>());
        resume = Domain.Ids.TypedId.Format(spawned.SubagentId);
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("continue", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<SubagentSuspended>());
        Assert.Contains(events.OfType<SubagentRunning>(), static running => running.Run == 2);
        Assert.Equal("Friday, as far as I found.", Assert.Single(events.OfType<SubagentCompleted>()).Summary);
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "read");
        string resumed = string.Concat(model.Requests[3].Messages.OfType<UserMessage>().Select(static message => message.Text));
        Assert.Contains("Historical: found by an earlier run", resumed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_child_killed_in_its_third_turn_resumes_from_its_second_checkpoint_with_each_side_effect_once()
    {
        // AC-4.17: the kill comes in the child's third turn; the resumed run continues after checkpoint 2.
        string resume = string.Empty;
        var model = new ReactiveModel(
            _ => Call("task", """{"profile":"implement","prompt":"Write notes.md from README.md."}"""),
            _ => Call("read", """{"path":"README.md"}"""),
            _ => Call("write", """{"path":"notes.md","content":"A calculator.","expectedSha256":"absent"}"""),
            _ => Call("read", """{"path":"notes.md"}"""),
            _ => Call("task", "{\"profile\":\"implement\",\"prompt\":\"Finish the notes.\",\"resumeFrom\":\"" + resume + "\"}"),
            _ => ModelScript.Say("The notes were written before the restart."),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["README.md"] = "# Calc";
        var killed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Tools.On("read", async call =>
        {
            if (call.Arguments.GetProperty("path").GetString() is not "notes.md")
            {
                return Testing.Tools.ScriptedToolHost.Succeeded(call, "{\"path\":\"README.md\",\"sha256\":\"" + Testing.Tools.ScriptedToolHost.Hex(Testing.Tools.ScriptedToolHost.DigestOf("# Calc")) + "\",\"text\":\"# Calc\",\"firstLine\":1,\"lastLine\":1,\"totalLines\":1,\"truncated\":false}");
            }

            // The Host dies in the child's third turn.
            killed.TrySetResult();
            await Testing.Waiting.UntilCancelledAsync(call.Cancellation);
            throw new OperationCanceledException(call.Cancellation);
        });
        SessionActor session = await bench.StartSessionAsync();
        Task interrupted = session.PromptAsync("write the notes", Ct);
        await killed.Task.WaitAsync(Ct);

        await bench.CrashAndRestartAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => interrupted);
        IReadOnlyList<EventPayload> before = await bench.EventsAsync(session.SessionId);
        SubagentSpawned spawned = Assert.Single(before.OfType<SubagentSpawned>());
        // Each turn checkpoints when it asks the model and when its call settles: the kill came in turn 3, after it
        // asked, so the last finished work is turn 2's, the write that succeeded.
        SubagentCheckpointed[] checkpoints = [.. before.OfType<SubagentCheckpointed>()];
        Assert.Equal([1, 1, 2, 2, 3], checkpoints.Select(static checkpoint => checkpoint.Turn));
        Assert.Equal("turn 2: write succeeded", checkpoints.Last(static checkpoint => checkpoint.Summary.Contains("succeeded", StringComparison.Ordinal)).Summary);
        Assert.Equal("turn 3: asking the model", checkpoints[^1].Summary);
        resume = Domain.Ids.TypedId.Format(spawned.SubagentId);
        SessionActor resumed = await bench.OpenSessionAsync(session.SessionId);
        await resumed.ResumeAsync(Ct);
        await resumed.PromptAsync("the Host restarted; continue", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Contains(events.OfType<SubagentRunning>(), static running => running.Run == 2);
        Assert.All(events.Skip(before.Count).OfType<SubagentCheckpointed>(), static checkpoint => Assert.True(checkpoint.Turn > 3, checkpoint.Turn + " does not continue the child's turns"));
        Assert.Single(events.OfType<SubagentCompleted>());
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "write" && !KernelBench.IsPreview(call));
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "read" && call.ArgsCanonical.Span.IndexOf("notes.md"u8) >= 0);
    }
}
