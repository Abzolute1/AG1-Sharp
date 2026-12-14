using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Subagents.ParallelSubagentTests;

namespace Ag1.Kernel.Tests.Subagents;

/// <summary>
/// Children that write, in parallel (parallel subagents of 2026-12-03): each claims the paths it will change when it is spawned, and
/// the journal records them; one whose claims overlap a running writer's waits for it; a write outside a child's claims is refused
/// before anything runs; and a crash in the middle of a parallel step loses no child and runs none twice.
/// </summary>
public sealed class ParallelWriterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Implement(string prompt, string claims) => "{\"profile\":\"implement\",\"prompt\":\"" + prompt + "\",\"claims\":" + claims + "}";

    private static string Write(string path) => "{\"path\":\"" + path + "\",\"content\":\"x\",\"expectedSha256\":\"absent\"}";

    [Fact]
    public async Task A_writer_whose_claims_overlap_a_running_one_waits_and_a_write_outside_its_claims_is_refused()
    {
        var thirdAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RoutedModel model = new RoutedModel()
            .Route("Change three things.", _ => Tasks(Implement("build one", "[\"src/a.txt\"]"), Implement("build two", "[\"src\"]"), Implement("build three", "[\"docs/\"]")), _ => ModelScript.Say("Changed."))
            .RouteAsync(
                "build one",
                async (_, stop) =>
                {
                    // One's first answer waits until three has asked: the two writers run together, their claims apart.
                    await thirdAsked.Task.WaitAsync(stop);
                    return CheckBench.Call("write", Write("src/a.txt"));
                },
                (_, _) => Task.FromResult(ModelScript.Say("one done")))
            .RouteAsync(
                "build three",
                (_, _) =>
                {
                    thirdAsked.TrySetResult();
                    return Task.FromResult(CheckBench.Call("write", Write("src/b.txt")));
                },
                (_, _) => Task.FromResult(ModelScript.Say("three done")))
            .Route("build two", _ => ModelScript.Say("two done"));
        await using KernelBench bench = await BenchAsync(model, agents: 3);
        bench.Tools.Environment = CheckBench.Environment();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Change three things.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        SubagentSpawned[] spawned = [.. events.OfType<SubagentSpawned>()];
        Assert.Equal([["src/a.txt"], ["docs"], ["src"]], spawned.Select(static child => child.Claims!.ToArray()));
        int oneEnded = CheckBench.Index(events, static payload => payload is SubagentCompleted { Summary: "one done" });
        int twoSpawned = CheckBench.Index(events, payload => payload is SubagentSpawned child && child.SubagentId == spawned[2].SubagentId);
        Assert.True(twoSpawned > oneEnded, "the writer of src started while the writer of src/a.txt ran");
        Assert.Equal(2, MostRunning(events));

        // Three's write of src/b.txt is outside its claims: nothing ran, and it was told why.
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "write" && !KernelBench.IsPreview(call));
        Assert.DoesNotContain(bench.Tools.Calls, static call => call.ArgsCanonical.Span.IndexOf("src/b.txt"u8) >= 0);
        Assert.Contains("outside what this subagent claimed", string.Concat(Results(model.Of("build three")[1])), StringComparison.Ordinal);
        Assert.Equal(3, events.OfType<SubagentCompleted>().Count());
    }

    [Fact]
    public async Task A_write_inside_its_claims_spelled_as_the_catalog_forgives_runs_and_one_outside_them_is_still_refused()
    {
        // Dev run of 2026-12-10: the claims judged the path as the model wrote it, so ./src/a.txt was refused as outside src/a.txt.
        RoutedModel model = new RoutedModel()
            .Route("Change one thing.", _ => Tasks(Implement("build one", "[\"src/a.txt\"]")), _ => ModelScript.Say("Changed."))
            .Route("build one", _ => CheckBench.Call("write", Write("./src/a.txt")), _ => CheckBench.Call("write", Write("ws:/src/b.txt")), _ => ModelScript.Say("one done"));
        await using KernelBench bench = await BenchAsync(model, agents: 1);
        bench.Tools.Environment = CheckBench.Environment();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Change one thing.", Ct);

        Assert.Equal("x", bench.Tools.Files["src/a.txt"]);
        Assert.False(bench.Tools.Files.ContainsKey("src/b.txt"));
        Assert.Single(bench.Tools.ToolCalls, static call => call.Tool is "write" && !KernelBench.IsPreview(call));
        IReadOnlyList<string> results = Results(model.Of("build one")[2]);
        Assert.DoesNotContain("outside what this subagent claimed", results[0], StringComparison.Ordinal);
        Assert.Contains("'src/b.txt' is outside what this subagent claimed", results[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Claims_are_for_writers_and_must_be_workspace_paths()
    {
        RoutedModel model = new RoutedModel()
            .Route("Claim badly.", _ => Tasks(Explore("scout claims", ",\"claims\":[\"src\"]"), Implement("build up", "[\"../outside\"]")), _ => ModelScript.Say("Refused."));
        await using KernelBench bench = await BenchAsync(model, agents: 2);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Claim badly.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<SubagentSpawned>());
        IReadOnlyList<string> results = Results(model.Of("Claim badly.")[1]);
        Assert.Contains("claims are for an implement subagent", results[0], StringComparison.Ordinal);
        Assert.Contains("claims", results[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_crash_in_the_middle_of_a_parallel_step_loses_no_child_and_runs_none_twice()
    {
        bool restarted = false;
        string[] resume = [];
        RoutedModel model = new RoutedModel()
            .Route("Work in parallel.", _ => Tasks(Implement("build left", "[\"left.txt\"]"), Explore("scout middle"), Implement("build right", "[\"right.txt\"]")))
            .Route("Go on after the restart.", _ => Tasks([.. resume]), _ => ModelScript.Say("All three finished."))
            .Route("build left", _ => CheckBench.Call("read", "{\"path\":\"in.txt\"}"), _ => ModelScript.Say("left done"))
            .Route("scout middle", _ => CheckBench.Call("read", "{\"path\":\"in.txt\"}"), _ => ModelScript.Say("middle done"))
            .Route("build right", _ => CheckBench.Call("read", "{\"path\":\"in.txt\"}"), _ => ModelScript.Say("right done"));
        await using KernelBench bench = await BenchAsync(model, agents: 3);
        bench.Tools.Environment = CheckBench.Environment();
        int reads = 0;
        var allReading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Tools.On("read", async call =>
        {
            // The Host dies while all three children wait on their reads; after the restart nothing reads again.
            if (restarted)
            {
                throw new InvalidOperationException("a child read again after the restart");
            }

            if (Interlocked.Increment(ref reads) == 3)
            {
                allReading.TrySetResult();
            }

            await Waiting.UntilCancelledAsync(call.Cancellation);
            throw new OperationCanceledException(call.Cancellation);
        });
        SessionActor session = await bench.StartSessionAsync();
        Task interrupted = session.PromptAsync("Work in parallel.", Ct);
        await allReading.Task.WaitAsync(Ct);

        await bench.CrashAndRestartAsync();
        restarted = true;
        await Assert.ThrowsAnyAsync<Exception>(() => interrupted);
        IReadOnlyList<EventPayload> before = await bench.EventsAsync(session.SessionId);
        SubagentSpawned[] spawned = [.. before.OfType<SubagentSpawned>()];
        Assert.Equal(3, spawned.Length);
        Assert.Equal(3, before.OfType<SubagentSuspended>().Count());
        resume = [.. spawned.Select(static child => "{\"profile\":\"" + (child.Profile == SubagentProfile.Implement ? "implement" : "explore") + "\",\"prompt\":\"Finish.\",\"resumeFrom\":\"" + TypedId.Format(child.SubagentId) + "\"}")];
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("Go on after the restart.", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(3, events.OfType<SubagentSpawned>().Count());
        Assert.Equal(3, events.OfType<SubagentRunning>().Count(static running => running.Run == 2));
        Assert.Equal(["left done", "middle done", "right done"], events.OfType<SubagentCompleted>().Select(static completed => completed.Summary).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(3, reads);

        // A resumed writer keeps its claims; the parent's interrupted operations stay interrupted.
        Assert.Equal([["left.txt"], ["right.txt"]], spawned.Where(static child => child.Claims is not null).Select(static child => child.Claims!.ToArray()));
        Assert.Equal(3, events.OfType<OpInterrupted>().Count(interrupted => spawned.Any(child => child.OperationId == interrupted.OperationId)));
    }
}
