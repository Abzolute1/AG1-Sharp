using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// Crash injection for a summarising compaction (audit 2026-12-02, V2): the journal fails at each of the appends a compaction makes,
/// in turn, from the summary's operation to the compile after the activation, and the process dies there. After recovery the session's
/// context is exactly what it was before the activation or exactly what it is after it, every request the journal names is put
/// together again byte for byte, the journal verifies, and the session goes on.
/// </summary>
public sealed class CompactionCrashTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_crash_at_any_append_of_a_compaction_leaves_the_context_before_or_after_its_activation_never_between()
    {
        // A run without a crash: which appends belong to the compaction.
        List<string[]> batches = [];
        await RunAsync(batch => batches.Add([.. batch.Events.Select(static one => one.Type)]), failAt: null);
        int reserved = batches.FindIndex(static types => types.Contains(EventTypes.CompactionReserved));
        int activated = batches.FindIndex(static types => types.Contains(EventTypes.CompactionActivated));
        Assert.True(reserved > 0 && activated > reserved, "the run without a crash compacted nothing");

        // The compaction's appends: from the first after the last message was recorded (its summary's operation) to the compile
        // after the activation. An append is numbered from 1; batch i of the run is append i + 1.
        int first = batches.FindLastIndex(reserved, static types => types.Contains(EventTypes.ContextRecorded)) + 1;
        int compiled = batches.FindIndex(activated, static types => types.Contains(EventTypes.ContextCompiled));
        int crashes = 0;
        for (int batch = first; batch <= compiled; batch++)
        {
            (bool after, string problem) = await CrashAtAsync(batch + 1);
            Assert.True(problem.Length == 0, string.Create(CultureInfo.InvariantCulture, $"a crash at batch {batch} ({string.Join(',', batches[batch])}): {problem}"));
            Assert.Equal(batch > activated, after);
            crashes++;
        }

        Assert.True(crashes >= 4, crashes.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The compacting session with the journal failing for good at append <paramref name="at"/>, then recovered and continued.</summary>
    private static async Task<(bool After, string Problem)> CrashAtAsync(int at)
    {
        (KernelBench bench, SessionId id) = await RunAsync(static _ => { }, failAt: at);
        await using (bench)
        {
            await bench.CrashAndRestartAsync();
            bench.WrapWriter = static writer => writer;
            var recovered = new CompactingModel((_, _) => CompactionTests.Summary("Read the four files."), _ => ModelScript.Say("Recovered."));
            bench.ModelOverride = recovered;
            SessionActor reopened = await bench.OpenSessionAsync(id);
            await reopened.ResumeAsync(Ct);

            // Before or after, never between: once recovered, the activation is in the journal or it is not, whole.
            IReadOnlyList<EventPayload> recovery = await bench.EventsAsync(id);
            bool after = recovery.OfType<CompactionActivated>().Any();
            if (after != (recovery.OfType<ContextRebased>().Count(static rebased => rebased.Reason == RebaseReason.CompactionActivated) == 1))
            {
                return (after, "the activation and its rebase are not in the journal together");
            }

            // The session goes on from that state, and may compact now; every request it sent is put together again.
            Kernel.Turns.TurnResult result = await reopened.PromptAsync("go on", Ct);
            if (result.Outcome != TurnOutcome.EndTurn)
            {
                return (after, $"the session did not go on: {result.Outcome} {result.ErrorMessage}");
            }

            IReadOnlyList<EventPayload> events = await bench.EventsAsync(id);
            bool marked = recovered.Requests[^1].Messages.OfType<UserMessage>().Any(static message => message.Text.Contains("are summarised below", StringComparison.Ordinal));
            if (marked != events.OfType<CompactionActivated>().Any())
            {
                return (after, "the last request does not show the compaction as the journal holds it");
            }

            IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, id, Ct);
            if (replayed.Count != events.OfType<ContextCompiled>().Count() || RequestBytes.Differences(recovered.Requests[^1], replayed[^1].Request!).Count > 0)
            {
                return (after, "the requests cannot be put together again from the journal");
            }

            return bench.Journal.Verify() is { IsValid: false } verification
                ? (after, "the journal does not verify: " + verification.Detail)
                : (after, string.Empty);
        }
    }

    /// <summary>The session of the compaction tests; every append is shown to <paramref name="seen"/>, and the one numbered <paramref name="failAt"/> and all after it fail.</summary>
    private static async Task<(KernelBench Bench, SessionId Id)> RunAsync(Action<AppendBatch> seen, int? failAt)
    {
        var model = new CompactingModel((_, _) => CompactionTests.Summary("Read the four files."), [.. CompactionTests.Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        KernelBench bench = await CompactionTests.BenchAsync(model);
        var failing = new FailingWriter.State(failAt);
        bench.WrapWriter = writer => new FailingWriter(writer, failing, seen);
        SessionActor session = await bench.StartSessionAsync();
        try
        {
            await session.PromptAsync("Read the files.", Ct);
        }
        catch (Exception died) when (died is not OperationCanceledException && failAt is not null)
        {
            // The process is dead from the failed append on; recovery follows.
        }

        if (failAt is null)
        {
            await bench.DisposeAsync();
        }

        return (bench, session.SessionId);
    }

    /// <summary>A journal writer that, from one numbered append on, fails every append as a dead disk would, and commits nothing.</summary>
    internal sealed class FailingWriter(IJournalWriter inner, FailingWriter.State state, Action<AppendBatch> seen) : IJournalWriter
    {
        public Epoch Epoch => inner.Epoch;

        public async ValueTask<AppendReceipt> AppendAsync(AppendBatch batch, CancellationToken cancellationToken)
        {
            if (++state.Appends >= state.FailAt)
            {
                throw new IOException("The journal's disk failed.");
            }

            seen(batch);
            return await inner.AppendAsync(batch, cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        /// <summary>The appends so far and the first that fails.</summary>
        public sealed class State(int? failAt)
        {
            public int? FailAt { get; } = failAt;

            public int Appends { get; set; }
        }
    }
}
