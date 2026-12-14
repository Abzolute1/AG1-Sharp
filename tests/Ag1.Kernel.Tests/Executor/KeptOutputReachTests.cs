using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Context;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Executor.KeptOutputTests;
using static Ag1.Kernel.Tests.Reviewing.ReviewGreet;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.ReviewBench;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// Who can read a kept output back, and when (2026-12-11). Its artifact is the session's: read and searched after the history is
/// summarised, and after a restart (<see cref="KeptOutputTests"/>). A subagent reads the outputs of its own commands, and not its
/// parent's: an id is a session's, and a parent that wants a child to see an output says what matters in the task. A reviewer reads
/// none: its head cannot carry the <c>artifact</c> tool under its ceiling, and it judges the work by running its own commands, never by
/// the output a worker's command printed, whose text a command chose.
/// </summary>
public sealed class KeptOutputReachTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IReadOnlyList<ModelEvent> Search(string id) => Call("artifact", "{\"op\":\"search\",\"id\":\"" + id + "\",\"query\":\"" + Needle + "\"}");

    private static IReadOnlyList<ModelEvent> Read(string id) => Call("artifact", "{\"op\":\"read\",\"id\":\"" + id + "\",\"lines\":\"1-2\"}");

    [Fact]
    public async Task A_kept_output_is_read_and_searched_after_the_history_before_it_was_summarised()
    {
        string? id = null;
        var model = new CompactingModel(
            (_, _) => CompactionTests.Summary("Run the tests and read the files."),
            [
                _ => Call("shell", Shell),
                requests =>
                {
                    id = Kept(requests[^1].ToolResults()[^1].Content);
                    return Call("read", "{\"path\":\"a.txt\"}");
                },
                .. CompactionTests.Reads("b.txt", "c.txt", "d.txt"),
                _ => Search(id!),
                _ => Read(id!),
                _ => ModelScript.Say("Done."),
            ]);
        await using KernelBench bench = await CompactionTests.BenchAsync(model);
        Writes(bench, TestLog());
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Run the tests, then read the files.", Ct);

        // The result that named the artifact was summarised away; the artifact is read all the same.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.NotEmpty(events.OfType<CompactionActivated>());
        Assert.DoesNotContain(model.Requests[^2].Messages.OfType<ToolResultMessage>(), message => message.Content.Contains("artifact: " + id, StringComparison.Ordinal));
        Assert.Contains(Needle, model.Requests[^2].ToolResults()[^1].Content, StringComparison.Ordinal);
        Assert.Contains("\n1| FAILED first_test: expected 2, got 3\n", model.Requests[^1].ToolResults()[^1].Content, StringComparison.Ordinal);
        Assert.True(bench.Journal.Verify().IsValid);
    }

    [Fact]
    public async Task A_subagent_reads_and_searches_its_own_kept_output_and_is_refused_its_parents()
    {
        string? parent = null;
        string? own = null;
        var model = new ReactiveModel(
            _ => Call("shell", Shell),
            requests =>
            {
                parent = Kept(requests[^1].ToolResults()[^1].Content);
                return Call("task", """{"profile":"explore","prompt":"Run the tests and find the needle."}""");
            },
            _ => Call("shell", Shell),
            requests =>
            {
                own = Kept(requests[^1].ToolResults()[^1].Content);
                return Search(own);
            },
            _ => Read(parent!),
            _ => ModelScript.Say("The needle is on line 5555."),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model, TestLog());
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Find the needle.", Ct);

        Assert.NotEqual(parent, own, StringComparer.Ordinal);
        Assert.Contains("artifact", model.Requests[2].Tools.Select(static tool => tool.Name), StringComparer.Ordinal);
        Assert.Contains(Needle, model.Requests[4].ToolResults()[^1].Content, StringComparison.Ordinal);
        ToolResultMessage refused = model.Requests[5].ToolResults()[^1];
        Assert.True(refused.IsError);
        Assert.Contains($"This session has no artifact {parent}", refused.Content, StringComparison.Ordinal);
        SubagentSpawned spawned = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<SubagentSpawned>());
        Assert.Contains((await bench.EventsAsync(spawned.ChildSessionId)).OfType<ArtifactRecorded>(), kept => string.Equals(kept.ArtifactId.ToString(), own, StringComparison.Ordinal) && kept.Kind == ArtifactKind.Output);
    }

    [Fact]
    public async Task A_reviewer_is_not_offered_artifact_and_reads_none_of_the_goals_outputs()
    {
        var model = new ReactiveModel(
            _ => AskForReview(),
            _ => RunGreet(),
            _ => RunShout(),
            _ => Call("artifact", "{\"op\":\"list\"}"),
            _ => Verdict([], [.. EnoughChecked, ShoutChecked]),
            _ => ModelScript.Say("Reviewed."));
        await using KernelBench bench = await CreateAsync(model);
        Work(bench, Module, "Hello, Ada!\n", "HELLO, ADA!\n");
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(Goal, Ct);

        Assert.DoesNotContain("artifact", model.Requests[1].Tools.Select(static tool => tool.Name), StringComparer.Ordinal);
        ToolResultMessage refused = model.Requests[4].ToolResults()[^1];
        Assert.True(refused.IsError);
        Assert.Contains("'artifact' is not a tool of this review", refused.Content, StringComparison.Ordinal);
        Assert.Contains("\"review\":\"passed\"", Result(model, 5), StringComparison.Ordinal);
    }
}
