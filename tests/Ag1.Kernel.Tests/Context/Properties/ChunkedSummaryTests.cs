using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// Audit 2026-12-02, V14: a summary request always fits. A session talks at length under a large window; its model is then changed for one
/// with a window too small for what was said, so the next request must be summarised and the summary request, built from what that request
/// shows, does not fit the window either. It is asked in parts, each of which fits as any request must, and the harness puts the parts'
/// summaries together item by item. A crash at any append of that compaction leaves the context before or after its activation, never
/// between, and the session goes on.
/// </summary>
public sealed class ChunkedSummaryTests
{
    private const int WideWindow = 80_000, SmallWindow = 40_000, Output = 4_096;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_summary_too_long_for_one_request_is_asked_in_parts_that_each_fit_and_put_together_item_by_item()
    {
        (KernelBench bench, SessionId id, CompactingModel model) = await RunAsync(static _ => { }, failAt: null);
        await using (bench)
        {
            Assert.True(model.Summaries.Count >= 2, $"{model.Summaries.Count} summary request(s)");
            int margin = WorkingMemory.DefaultMargin(SmallWindow);
            foreach (ModelRequest asked in model.Summaries)
            {
                Assert.Contains(asked.Messages.OfType<UserMessage>(), static message => message.Text.StartsWith("[Part ", StringComparison.Ordinal));
                long units = asked.System.Length + Encoding.UTF8.GetString(ModelCodec.EncodeTools(asked.Tools)).Length + asked.Messages.Sum(Projected.UnitsOf);
                Assert.True(((units + 2) / 3) + Output + margin <= SmallWindow, string.Create(CultureInfo.InvariantCulture, $"a summary request of {units} units does not fit a window of {SmallWindow}"));
            }

            IReadOnlyList<EventPayload> events = await bench.EventsAsync(id);
            CompactionActivated activated = Assert.Single(events.OfType<CompactionActivated>());
            ArtifactRecorded summary = events.OfType<ArtifactRecorded>().Single(artifact => artifact.ArtifactId == activated.SummaryRef);
            using JsonDocument combined = JsonDocument.Parse(await ArtifactContent.ReadAsync(bench.Writer.Blobs, summary, Ct));
            string[] decisions = [.. combined.RootElement.GetProperty("decisions").EnumerateArray().Select(static item => item.GetString()!)];
            Assert.Equal([.. Enumerable.Range(0, model.Summaries.Count).Select(static part => "Decided in part " + part.ToString(CultureInfo.InvariantCulture))], decisions);
            Assert.Equal("The objective as part " + (model.Summaries.Count - 1).ToString(CultureInfo.InvariantCulture) + " has it.", combined.RootElement.GetProperty("objective").GetString());
            Assert.Equal(TurnOutcome.EndTurn, events.OfType<TurnEnded>().Last().Outcome);
        }
    }

    [Fact]
    public async Task A_summary_request_the_provider_finds_too_long_is_split_in_two_and_asked_again_a_bounded_number_of_times()
    {
        // The reference's retry.rs, where it still applies: dropping the oldest groups would lose them, so the groups are asked in parts.
        var model = new CompactingModel(
            static (request, index) => index == 0 ? [new Error(Domain.Errors.ErrorClass.Capacity, "AG1-PRV-018")] : Part(request, index),
            [.. CompactionTests.Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await CompactionTests.BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        Assert.True(model.Summaries.Count >= 3, $"{model.Summaries.Count} summary request(s)");
        Assert.DoesNotContain(model.Summaries[0].Messages.OfType<UserMessage>(), static message => message.Text.StartsWith("[Part ", StringComparison.Ordinal));
        Assert.All(model.Summaries.Skip(1).Take(2), static asked => Assert.Contains(asked.Messages.OfType<UserMessage>(), static message => message.Text.StartsWith("[Part ", StringComparison.Ordinal)));
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ArtifactRecorded summary = events.OfType<ArtifactRecorded>().First(artifact => artifact.ArtifactId == events.OfType<CompactionActivated>().First().SummaryRef);
        Assert.Equal("submit_summary", summary.Tool);

        // A provider that overflows every request gets at most three splits, and the harness's checkpoint stands.
        var always = new CompactingModel(static (_, _) => [new Error(Domain.Errors.ErrorClass.Capacity, "AG1-PRV-018")], [.. CompactionTests.Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench overflowing = await CompactionTests.BenchAsync(always);
        SessionActor other = await overflowing.StartSessionAsync();
        await other.PromptAsync("Read the files.", Ct);
        int perCompaction = always.Summaries.Count / Math.Max(1, (await overflowing.EventsAsync(other.SessionId)).OfType<CompactionActivated>().Count());
        Assert.InRange(perCompaction, 1, 1 + (2 * Kernel.Context.Compaction.SummaryInput.MaxSplits));
    }

    [Fact]
    public async Task A_crash_at_any_append_of_a_compaction_asked_in_parts_leaves_the_context_before_or_after_it_never_between()
    {
        List<string[]> batches = [];
        (KernelBench clean, _, _) = await RunAsync(batch => batches.Add([.. batch.Events.Select(static one => one.Type)]), failAt: null);
        await clean.DisposeAsync();
        int reserved = batches.FindIndex(static types => types.Contains(EventTypes.CompactionReserved));
        int activated = batches.FindIndex(static types => types.Contains(EventTypes.CompactionActivated));
        Assert.True(reserved > 0 && activated > reserved, "the run without a crash compacted nothing");
        int first = batches.FindLastIndex(reserved, static types => types.Contains(EventTypes.ContextRecorded)) + 1;
        int compiled = batches.FindIndex(activated, static types => types.Contains(EventTypes.ContextCompiled));
        Assert.True(compiled - first >= 3, string.Create(CultureInfo.InvariantCulture, $"only {compiled - first + 1} appends belong to the compaction"));
        for (int batch = first; batch <= compiled; batch++)
        {
            (KernelBench bench, SessionId id, _) = await RunAsync(static _ => { }, failAt: batch + 1);
            await using (bench)
            {
                await bench.CrashAndRestartAsync();
                bench.WrapWriter = static writer => writer;
                var recovered = new CompactingModel(Part, _ => ModelScript.Say("Recovered."));
                bench.ModelOverride = recovered;
                SessionActor reopened = await bench.OpenSessionAsync(id);
                await reopened.ResumeAsync(Ct);
                IReadOnlyList<EventPayload> recovery = await bench.EventsAsync(id);
                bool after = recovery.OfType<CompactionActivated>().Any();
                Assert.Equal(after, recovery.OfType<ContextRebased>().Count(static rebased => rebased.Reason == RebaseReason.CompactionActivated) == 1);
                Assert.Equal(batch > activated, after);

                Kernel.Turns.TurnResult result = await reopened.PromptAsync("go on", Ct);
                Assert.True(result.Outcome == TurnOutcome.EndTurn, string.Create(CultureInfo.InvariantCulture, $"a crash at batch {batch} ({string.Join(',', batches[batch])}): {result.Outcome} {result.ErrorMessage}"));
                IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, id, Ct);
                Assert.Empty(RequestBytes.Differences(recovered.Requests[^1], replayed[^1].Request!));
                Assert.True(bench.Journal.Verify().IsValid);
            }
        }
    }

    /// <summary>A part's summary, each with a decision and an objective of its own, so that what the harness put together shows each part.</summary>
    private static IReadOnlyList<ModelEvent> Part(ModelRequest request, int index) => Call(
        "submit_summary",
        "{\"objective\":\"The objective as part " + index.ToString(CultureInfo.InvariantCulture) + " has it.\",\"currentState\":\"Talking.\",\"nextSteps\":[],\"failedApproaches\":[],\"decisions\":[\"Decided in part " + index.ToString(CultureInfo.InvariantCulture) + "\"],\"openItems\":[],\"fileRefs\":[],\"evidenceRefs\":[]}");

    /// <summary>
    /// Three long turns under a wide window, then, under a model whose window is small, a fourth that needs a summary; every append after the
    /// change of model is shown to <paramref name="seen"/>, and the one numbered <paramref name="failAt"/> and all after it fail.
    /// </summary>
    private static async Task<(KernelBench Bench, SessionId Id, CompactingModel Model)> RunAsync(Action<AppendBatch> seen, int? failAt)
    {
        var model = new CompactingModel(Part, _ => ModelScript.Say("Noted."), _ => ModelScript.Say("Noted."), _ => ModelScript.Say("Noted."), _ => ModelScript.Say("Done."));
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Options = bench.Options with { Context = new CompilerOptions(WideWindow), MaxOutputTokens = Output };
        SessionActor session = await bench.StartSessionAsync();
        for (int turn = 1; turn <= 3; turn++)
        {
            await session.PromptAsync(Long(turn, 36_000), Ct);
        }

        await bench.CrashAndRestartAsync();
        bench.Options = bench.Options with { Context = new CompilerOptions(SmallWindow) };
        bench.ModelOverride = model;
        var failing = new CompactionCrashTests.FailingWriter.State(failAt);
        bench.WrapWriter = writer => new CompactionCrashTests.FailingWriter(writer, failing, seen);
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        try
        {
            await reopened.ResumeAsync(Ct);
            await reopened.PromptAsync(Long(4, 30_000), Ct);
        }
        catch (Exception died) when (died is not OperationCanceledException && failAt is not null)
        {
            // The process is dead from the failed append on; recovery follows.
        }

        return (bench, session.SessionId, model);
    }

    /// <summary>A prompt of about <paramref name="units"/> characters of plain talk, which no rung below a summary can reduce.</summary>
    private static string Long(int turn, int units) =>
        string.Concat(Enumerable.Range(0, (units / 40) + 1).Select(line => string.Create(CultureInfo.InvariantCulture, $"turn {turn} line {line:D4}: what the user said at length here\n")))[..units];
}
