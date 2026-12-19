using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>Regression coverage for a sustained analysis-only loop inside one executing goal turn.</summary>
public sealed class ProgressCheckpointTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_checkpoint_appears_after_eight_observation_calls_and_clears_after_a_workspace_change()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int index = 1; index <= 8; index++)
        {
            // Listings teach nothing a read did not: a read of lines not yet read would not count (2026-12-10).
            int folder = index;
            steps.Add(_ => ModelScript.Call(($"ls{folder}", "ls", $$"""{"path":"notes{{folder}}"}""")));
        }

        steps.Add(_ => ModelScript.Call(("write", "write", """{"path":"result.md","content":"fixed\n"}""")));
        steps.Add(_ => ModelScript.Say("Changed and ready to verify."));

        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        for (int index = 1; index <= 8; index++)
        {
            bench.Tools.Files[$"notes{index}.md"] = $"note {index}\n";
        }

        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(new GoalSpec("Repair the notes", [], GoalMode.Direct), Ct);

        Assert.True(model.Requests.Count >= 10, $"Expected the ten scripted requests, got {model.Requests.Count}.");
        string checkpointTail = Tail(model.Requests[8]);
        Assert.DoesNotContain("<progress_checkpoint>", Tail(model.Requests[7]), StringComparison.Ordinal);
        Assert.Contains("<progress_checkpoint>", checkpointTail, StringComparison.Ordinal);
        Assert.Contains("observation calls have settled this turn without a workspace change", checkpointTail, StringComparison.Ordinal);
        Assert.DoesNotContain("<progress_checkpoint>", Tail(model.Requests[9]), StringComparison.Ordinal);
        Assert.Equal("fixed\n", bench.Tools.Files["result.md"]);
    }

    [Fact]
    public async Task Failed_shell_commands_do_not_reset_the_checkpoint_as_workspace_progress()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int index = 1; index <= 8; index++)
        {
            int command = index;
            steps.Add(_ => ModelScript.Call(("shell" + command, "shell", $$"""{"command":"Remove-Item smoke{{command}}.test.mjs"}""")));
        }

        steps.Add(_ => ModelScript.Say("The cleanup command is still unavailable."));

        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.On("shell", static call => ScriptedToolHost.RunAsync(call, "Access is denied.\n", exitCode: 1));
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Finish the cleanup", [], GoalMode.Direct), Ct);

        Assert.True(model.Requests.Count >= 9, $"Expected the request after eight failed commands, got {model.Requests.Count}.");
        Assert.Contains("<progress_checkpoint>", Tail(model.Requests[8]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Access_denied_in_a_zero_exit_shell_tail_enters_repair_mode()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("cleanup-one", "shell", """{"command":"Remove-Item stray.mjs; Get-ChildItem"}""")),
            _ => ModelScript.Call(("cleanup-two", "shell", """{"command":"del stray.mjs & dir"}""")),
            _ => ModelScript.Say("The denied cleanup is not part of the delivery; I will continue with validation."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.On("shell", static call => ScriptedToolHost.RunAsync(call, "Access is denied.\n", exitCode: 0));
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Finish the delivery", [], GoalMode.Direct), Ct);

        Assert.True(model.Requests.Count >= 3, $"Expected the request after two masked cleanup failures, got {model.Requests.Count}.");
        string checkpointTail = Tail(model.Requests[2]);
        Assert.Contains("REPAIR MODE", checkpointTail, StringComparison.Ordinal);
        Assert.Contains("implementation or verification commands have failed", checkpointTail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_failed_commands_enter_focused_repair_mode_before_a_broad_retry()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("compile-one", "read", """{"path":"missing-build-output.txt"}""")),
            _ => ModelScript.Call(("compile-two", "read", """{"path":"missing-build-output.txt"}""")),
            _ => ModelScript.Say("I will use the error to make one focused fix."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.On("read", static call => ValueTask.FromResult(ScriptedToolHost.Failed(call, Ag1.Domain.Errors.ErrorCodes.PathIoFailed, "The build output is unavailable.")));
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Repair the build", [], GoalMode.Direct), Ct);

        Assert.True(model.Requests.Count >= 3, $"Expected the request after two failed commands, got {model.Requests.Count}.");
        string checkpointTail = Tail(model.Requests[2]);
        Assert.Contains("REPAIR MODE", checkpointTail, StringComparison.Ordinal);
        Assert.Contains("choose one smallest repair", checkpointTail, StringComparison.Ordinal);
        Assert.Contains("Do not restart a broad inventory", checkpointTail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_first_failed_command_prompts_a_scoped_diagnosis_not_a_global_capability_claim()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("source", "read", """{"path":"missing-source.json"}""")),
            _ => ModelScript.Say("I will inspect the exact failure before selecting a substitute."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.On("read", static call => ValueTask.FromResult(ScriptedToolHost.Failed(call, Ag1.Domain.Errors.ErrorCodes.PathIoFailed, "The exact source path was not found.")));
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Load the source", [], GoalMode.Direct), Ct);

        Assert.True(model.Requests.Count >= 2, $"Expected a request after the failed read, got {model.Requests.Count}.");
        string checkpointTail = Tail(model.Requests[1]);
        Assert.Contains("Its receipt establishes only the exact command, target and containment tier that failed", checkpointTail, StringComparison.Ordinal);
        Assert.Contains("does not establish that a broader capability, package source or toolchain is unavailable", checkpointTail, StringComparison.Ordinal);
        Assert.DoesNotContain("DURABLE EXTERNAL BLOCKER", checkpointTail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_checkpoint_after_three_timeouts_asks_for_a_new_approach_once()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int index = 1; index <= 3; index++)
        {
            int command = index;
            steps.Add(_ => ModelScript.Call(("shell" + command, "shell", $$"""{"command":"node slow-check{{command}}.js"}""")));
        }

        steps.Add(_ => ModelScript.Say("I will use the available evidence instead of another probe."));

        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.On("shell", static call => ScriptedToolHost.RunAsync(call, string.Empty, exitCode: null, timedOut: true));
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Finish the integration", [], GoalMode.Direct), Ct);

        Assert.Equal(3, (await bench.EventsAsync(session.SessionId)).OfType<OpFailed>().Count(static failed => string.Equals(failed.ErrorCode, "AG1-TOL-005", StringComparison.Ordinal)));
        Assert.True(model.Requests.Count >= 4, $"Expected the request after three timeouts, got {model.Requests.Count}.");
        string checkpointTail = Tail(model.Requests[3]);
        Assert.Contains("<progress_checkpoint>", checkpointTail, StringComparison.Ordinal);
        Assert.Contains("tool calls have reached their time limits", checkpointTail, StringComparison.Ordinal);
        Assert.Contains("do not spend another call merely probing the same capability", checkpointTail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_successful_shell_command_still_resets_the_checkpoint()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int index = 1; index <= 8; index++)
        {
            int command = index;
            steps.Add(_ => ModelScript.Call(("shell" + command, "shell", $$"""{"command":"echo shell-{{command}}"}""")));
        }

        steps.Add(_ => ModelScript.Say("The successful command reset the observation streak."));

        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        int calls = 0;
        bench.Tools.On("shell", call => ScriptedToolHost.RunAsync(call, string.Empty, exitCode: ++calls == 8 ? 0 : 1));
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Exercise the shell checkpoint", [], GoalMode.Direct), Ct);

        Assert.True(model.Requests.Count >= 9, $"Expected the request after the successful shell command, got {model.Requests.Count}.");
        Assert.DoesNotContain("<progress_checkpoint>", Tail(model.Requests[8]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Network_failures_do_not_create_a_goal_long_capability_blocker()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("dns-one", "shell", """{"command":"Invoke-WebRequest https://cdn.example.test"}""")),
            _ => ModelScript.Say("I will continue in the next turn."),
            _ => ModelScript.Call(("dns-two", "shell", """{"command":"Resolve-DnsName cdn.example.test"}""")),
            _ => ModelScript.Say("The second command has a separate receipt; I will inspect that evidence."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with { ContinueGoals = true };
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.On("shell", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, """{"shell":"powershell","exitCode":0,"timedOut":false,"outputLimit":false,"outputBytes":0,"outputSha256":"","tail":"DOWNLOAD_FAIL: The remote name could not be resolved.","blocked":"network"}""", EffectCertainty.None)));

        SessionActor session = await bench.StartSessionAsync();
        await session.StartGoalAsync(new GoalSpec("Validate the CDN page", [], GoalMode.Direct), Ct);

        Assert.True(model.Requests.Count >= 4, $"Expected the continuation and second command, got {model.Requests.Count} requests.");
        Assert.All(model.Requests, request => Assert.DoesNotContain("DURABLE EXTERNAL BLOCKER", Tail(request), StringComparison.Ordinal));
        string continuation = model.Requests[2].Messages.OfType<UserMessage>().Last().Text;
        Assert.Contains("From the harness, not the owner", continuation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_idle_goal_continuation_gets_an_explicit_action_nudge()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Say("I will think through the implementation first."),
            _ => ModelScript.Call(("read-brief", "read", """{"path":"brief.md"}""")),
            _ => ModelScript.Say("The brief is now read."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with { ContinueGoals = true };
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.Files["brief.md"] = "Start with one concrete action.\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Implement the brief", [], GoalMode.Direct), Ct);

        Assert.True(model.Requests.Count >= 2, $"Expected an automatic continuation after an idle first turn, got {model.Requests.Count} requests.");
        string continuation = model.Requests[1].Messages.OfType<UserMessage>().Last().Text;
        Assert.Contains("preceding goal turn ended without a tool call", continuation, StringComparison.Ordinal);
        Assert.Contains("Do not restate a plan", continuation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reading_a_long_file_once_in_chunks_never_shows_the_checkpoint()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int offset = 1; offset <= SpecLines; offset += Chunk)
        {
            int from = offset;
            steps.Add(_ => ModelScript.Call(($"spec{from}", "read", $$"""{"path":"SPEC.md","offset":{{from}},"limit":{{Chunk}}}""")));
        }

        steps.Add(_ => ModelScript.Say("The specification is read."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await SpecBenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build what SPEC.md says", [], GoalMode.Direct), Ct);

        Assert.Equal(steps.Count, model.Requests.Count);
        Assert.True(steps.Count > ProgressCheckpoint.AfterObservations + 1);
        Assert.All(model.Requests, request => Assert.DoesNotContain("<progress_checkpoint>", Tail(request), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reading_the_same_lines_again_counts_as_observation()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int offset = 1; offset <= SpecLines; offset += Chunk)
        {
            int from = offset;
            steps.Add(_ => ModelScript.Call(($"spec{from}", "read", $$"""{"path":"SPEC.md","offset":{{from}},"limit":{{Chunk}}}""")));
        }

        int firstPass = steps.Count;
        for (int again = 0; again < ProgressCheckpoint.AfterObservations; again++)
        {
            int from = 1 + (again * Chunk);
            steps.Add(_ => ModelScript.Call(($"again{from}", "read", $$"""{"path":"SPEC.md","offset":{{from}},"limit":{{Chunk}}}""")));
        }

        steps.Add(_ => ModelScript.Say("Read twice."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await SpecBenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build what SPEC.md says", [], GoalMode.Direct), Ct);

        int shown = firstPass + ProgressCheckpoint.AfterObservations;
        Assert.True(model.Requests.Count > shown, $"Expected the request after the re-reads, got {model.Requests.Count}.");
        Assert.DoesNotContain("<progress_checkpoint>", Tail(model.Requests[shown - 1]), StringComparison.Ordinal);
        Assert.Contains("observation calls have settled this turn without a workspace change", Tail(model.Requests[shown]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_direct_goal_that_only_lists_and_greps_still_gets_the_checkpoint_after_eight()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int index = 1; index <= 4; index++)
        {
            int call = index;
            steps.Add(_ => ModelScript.Call(($"ls{call}", "ls", $$"""{"path":"src{{call}}"}""")));
            steps.Add(_ => ModelScript.Call(($"grep{call}", "grep", $$"""{"pattern":"export{{call}}"}""")));
        }

        steps.Add(_ => ModelScript.Say("Listed."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Map the project", [], GoalMode.Direct), Ct);

        Assert.True(model.Requests.Count >= 9, $"Expected the request after eight listings, got {model.Requests.Count}.");
        Assert.DoesNotContain("<progress_checkpoint>", Tail(model.Requests[7]), StringComparison.Ordinal);
        Assert.Contains("observation calls have settled this turn without a workspace change", Tail(model.Requests[8]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Todo_and_task_state_calls_are_never_observations()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int index = 1; index <= 6; index++)
        {
            int item = index;
            steps.Add(_ => ModelScript.Call(($"todo{item}", "todo", $$"""{"op":"add","text":"module {{item}}"}""")));
        }

        steps.Add(_ => ModelScript.Call(("focus", "task_state", """{"op":"set_focus","objective":"build the modules"}""")));
        steps.Add(_ => ModelScript.Call(("state", "task_state", """{"op":"get"}""")));
        steps.Add(_ => ModelScript.Call(("list", "todo", """{"op":"list"}""")));
        steps.Add(_ => ModelScript.Say("Listed the work."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build the modules", [], GoalMode.Direct), Ct);

        Assert.Equal(steps.Count, model.Requests.Count);
        Assert.All(model.Requests, request => Assert.DoesNotContain("<progress_checkpoint>", Tail(request), StringComparison.Ordinal));
    }

    private const int SpecLines = 2568;

    private const int Chunk = 300;

    /// <summary>A bench whose <c>read</c> answers as the real tool does: the lines asked for of a 2,568-line SPEC.md, numbered, with the file's digest.</summary>
    private static async Task<KernelBench> SpecBenchAsync(ReactiveModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Tools.On("read", static call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, SpecRead(call))));
        return bench;
    }

    private static string SpecRead(ScriptedCall call)
    {
        int first = call.Arguments.TryGetProperty("offset", out System.Text.Json.JsonElement offset) ? offset.GetInt32() : 1;
        int limit = call.Arguments.TryGetProperty("limit", out System.Text.Json.JsonElement asked) ? asked.GetInt32() : 2000;
        int last = Math.Min(SpecLines, first + limit - 1);
        string text = string.Concat(Enumerable.Range(first, last - first + 1).Select(static line => $"{line}: rule {line}\\n"));
        string next = last < SpecLines ? (last + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : "null";
        return $$"""{"path":"SPEC.md","sha256":"{{new string('a', 64)}}","bytes":144113,"firstLine":{{first}},"lineCount":{{last - first + 1}},"totalLines":{{SpecLines}},"truncated":false,"nextOffset":{{next}},"text":"{{text}}"}""";
    }

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;
}
