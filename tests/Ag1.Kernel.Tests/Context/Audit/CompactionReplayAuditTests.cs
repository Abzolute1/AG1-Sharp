using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context.Audit;

/// <summary>
/// Audit of 2026-12-02, context virtualization: a session that was compacted (R7) must still satisfy CV-1, CV-5 and
/// CV-8 — every request it made is put together again from the journal and the blob store alone, the compile after an
/// activation is journaled as the rebase it is (§7.12.6 rule 1), and a restart goes on with the history it sent.
/// </summary>
public sealed class CompactionReplayAuditTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(KernelBench Bench, CompactingModel Model, SessionActor Session)> CompactedAsync()
    {
        var model = new CompactingModel((_, _) => CompactionTests.Summary("Read the four files."), [.. CompactionTests.Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        KernelBench bench = await CompactionTests.BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Read the files.", Ct);
        Assert.NotEmpty((await bench.EventsAsync(session.SessionId)).OfType<CompactionActivated>());
        return (bench, model, session);
    }

    [Fact]
    public async Task CV8_every_request_of_a_compacted_session_is_put_together_again_from_the_journal()
    {
        (KernelBench bench, CompactingModel model, SessionActor session) = await CompactedAsync();
        await using (bench)
        {
            IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, session.SessionId, Ct);

            Assert.Equal(model.Requests.Count, replayed.Count);
            Assert.All(Enumerable.Range(0, model.Requests.Count), at => Assert.Empty(RequestBytes.Differences(model.Requests[at], replayed[at].Request!)));
        }
    }

    [Fact]
    public async Task CV1_the_first_compile_after_an_activation_is_journaled_as_a_compaction_rebase()
    {
        (KernelBench bench, _, SessionActor session) = await CompactedAsync();
        await using (bench)
        {
            IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
            int activated = events.Select((payload, index) => (payload, index)).First(static pair => pair.payload is CompactionActivated).index;
            int compiled = events.Select((payload, index) => (payload, index)).First(pair => pair.index > activated && pair.payload is ContextCompiled).index;

            // Messages 1 to the cut left the projection: the bytes an earlier request sent changed, so a rebase stands between.
            Assert.Contains(events.Skip(activated).Take(compiled - activated), static payload => payload is ContextRebased { Reason: RebaseReason.CompactionActivated });
            Assert.True(((ContextCompiled)events[compiled]).Compile!.Rebase, "the compile after an activation does not report itself as a rebase");
        }
    }

    [Fact]
    public async Task CV5_a_compacted_session_reopened_after_a_crash_goes_on_with_the_history_it_sent()
    {
        (KernelBench bench, CompactingModel model, SessionActor session) = await CompactedAsync();
        await using (bench)
        {
            ModelRequest last = model.Requests[^1];
            int before = (await bench.EventsAsync(session.SessionId)).Count;

            await bench.CrashAndRestartAsync();
            var next = FakeModelProvider.Answering(ModelScript.Say("And on."));
            bench.ModelOverride = next;
            SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
            await reopened.ResumeAsync(Ct);
            await reopened.PromptAsync("go on", Ct);

            EventPayload[] after = [.. (await bench.EventsAsync(session.SessionId)).Skip(before)];
            ContextCompiled first = after.OfType<ContextCompiled>().First();
            Assert.False(first.Compile!.Rebase, "the first request after the restart rebased");
            Assert.All(Enumerable.Range(0, last.Messages.Count - 1), at => Assert.True(RequestPrefix.SameBytes(last.Messages[at], next.Requests[0].Messages[at]), $"message {at + 1} of the compacted history changed after the restart"));
        }
    }
}
