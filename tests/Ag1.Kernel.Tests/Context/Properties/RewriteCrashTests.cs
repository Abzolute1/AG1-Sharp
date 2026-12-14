using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// Crash injection for the rewrite scheduler (context pass 2B): the journal fails at each append around every rewrite of a session — the
/// guard's, several within one long turn in a small window — and the process dies there. After recovery a rewrite is in the
/// journal whole, with its reductions, its compile and its request, or not at all; every request the journal names is put together again
/// byte for byte; the journal verifies; and the session goes on.
/// </summary>
public sealed class RewriteCrashTests
{
    private const int Rounds = 24;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_crash_at_any_append_around_a_rewrite_leaves_the_rewrite_whole_or_absent()
    {
        // A run without a crash: which appends hold a rewrite.
        List<string[]> batches = [];
        List<RewriteTrigger> triggers = [];
        await RunAsync(batch => batches.Add([.. batch.Events.Select(static one => one.Type)]), failAt: null, triggers);
        int[] rewrites = [.. batches.Select(static (types, index) => (types, index)).Where(static batch => batch.types.Contains(EventTypes.ContextRebased)).Select(static batch => batch.index)];
        Assert.Contains(RewriteTrigger.Headroom, triggers);

        int crashes = 0;
        foreach (int batch in rewrites.SelectMany(static rewrite => new[] { rewrite - 1, rewrite, rewrite + 1 }).Where(batch => batch >= 0 && batch < batches.Count).Distinct())
        {
            string problem = await CrashAtAsync(batch + 1);
            Assert.True(problem.Length == 0, string.Create(CultureInfo.InvariantCulture, $"a crash at batch {batch} ({string.Join(',', batches[batch])}): {problem}"));
            crashes++;
        }

        Assert.True(crashes >= 4, crashes.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The session with the journal failing for good at append <paramref name="at"/>, then recovered and continued; empty when all is well.</summary>
    private static async Task<string> CrashAtAsync(int at)
    {
        (KernelBench bench, SessionId id) = await RunAsync(static _ => { }, failAt: at, []);
        await using (bench)
        {
            await bench.CrashAndRestartAsync();
            bench.WrapWriter = static writer => writer;
            bench.Answer(ModelScript.Say("Recovered."), ModelScript.Say("Again."));
            SessionActor reopened = await bench.OpenSessionAsync(id);
            await reopened.ResumeAsync(Ct);

            // Whole or absent: every rebase stands in the batch of its own compile, which its request follows.
            IReadOnlyList<EventPayload> recovered = await bench.EventsAsync(id);
            if (Torn(recovered) is { } torn)
            {
                return torn;
            }

            Kernel.Turns.TurnResult result = await reopened.PromptAsync("go on", Ct);
            if (result.Outcome != TurnOutcome.EndTurn)
            {
                return $"the session did not go on: {result.Outcome} {result.ErrorMessage}";
            }

            IReadOnlyList<EventPayload> events = await bench.EventsAsync(id);
            IReadOnlyList<ReplayedRequest> replayed = await ContextReplay.ReplayAsync(bench.Reader, bench.Writer.Blobs, id, Ct);
            if (replayed.Count != events.OfType<ContextCompiled>().Count() || RequestBytes.Differences(bench.Model.Requests[^1], replayed[^1].Request!).Count > 0)
            {
                return "the requests cannot be put together again from the journal";
            }

            return Torn(events) ?? (bench.Journal.Verify() is { IsValid: false } verification ? "the journal does not verify: " + verification.Detail : string.Empty);
        }
    }

    /// <summary>What is wrong with the rewrites of <paramref name="events"/>: a rebase not followed by its compile and its request; null when none is.</summary>
    private static string? Torn(IReadOnlyList<EventPayload> events)
    {
        for (int index = 0; index < events.Count; index++)
        {
            if (events[index] is not ContextRebased rebased)
            {
                continue;
            }

            ContextCompiled? compiled = events.Skip(index).OfType<ContextCompiled>().FirstOrDefault();
            int requested = events.Skip(index).ToList().FindIndex(static one => one is TurnModelRequested);
            if (compiled is null || (compiled.TurnId, compiled.Request) != (rebased.TurnId, rebased.Request) || requested < 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"the rebase of request {rebased.Request} stands without its compile and its request");
            }
        }

        return null;
    }

    /// <summary>
    /// A session that reads <see cref="Rounds"/> files in one turn in a small window — the guard rewrites within it — and is then asked
    /// again. Every append is shown to <paramref name="seen"/>; the one numbered
    /// <paramref name="failAt"/> and all after it fail. The triggers of the rewrites go to <paramref name="triggers"/>.
    /// </summary>
    private static async Task<(KernelBench Bench, SessionId Id)> RunAsync(Action<AppendBatch> seen, int? failAt, List<RewriteTrigger> triggers)
    {
        IReadOnlyList<ModelEvent>[] script =
        [
            .. Enumerable.Range(1, Rounds).Select(static round => ModelScript.Call(($"c{round}", "read", $$"""{"path":"f{{round}}.txt"}"""))),
            ModelScript.Say("Done."),
            ModelScript.Say("Settled."),
        ];
        KernelBench bench = await KernelBench.CreateAsync(script);
        bench.Options = bench.Options with { Context = new CompilerOptions(17_000) };
        bench.Catalog = SurfaceCatalog.OfP3();
        for (int file = 1; file <= Rounds; file++)
        {
            bench.Tools.Files[string.Create(CultureInfo.InvariantCulture, $"f{file}.txt")] =
                string.Concat(Enumerable.Range(0, 40).Select(line => string.Create(CultureInfo.InvariantCulture, $"file {file} line {line}: text of an ordinary length, read by a tool\n")));
        }

        var failing = new CompactionCrashTests.FailingWriter.State(failAt);
        bench.WrapWriter = writer => new CompactionCrashTests.FailingWriter(writer, failing, seen);
        SessionActor session = await bench.StartSessionAsync();
        try
        {
            await session.PromptAsync("read them all", Ct);
            await session.PromptAsync("and settle", Ct);
        }
        catch (Exception died) when (died is not OperationCanceledException && failAt is not null)
        {
            // The process is dead from the failed append on; recovery follows.
        }

        if (failAt is null)
        {
            triggers.AddRange((await bench.EventsAsync(session.SessionId)).OfType<ContextRebased>().Select(static rebased => rebased.Rewrite?.Trigger ?? RewriteTrigger.None));
            await bench.DisposeAsync();
        }

        return (bench, session.SessionId);
    }
}
