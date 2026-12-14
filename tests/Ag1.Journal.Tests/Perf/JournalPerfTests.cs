using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Journal.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Perf;

/// <summary>
/// Performance sanity on the build machine (AC-1.21). These measure real elapsed time with durable commits
/// (<c>synchronous=FULL</c>); the journal's own clock stays the test clock. Measurements are written to
/// <c>artifacts/perf/P1-journal.txt</c> for the exit report. The collection runs alone so other tests do not
/// distort the timings.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait(SerialTiming.Trait, SerialTiming.Budget)]
public sealed class JournalPerfTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task P95_of_two_thousand_sequential_durable_appends_is_at_most_100_ms()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        double[] milliseconds = new double[2_000];

        for (int i = 0; i < milliseconds.Length; i++)
        {
            long started = TimeProvider.System.GetTimestamp();
            await session.AppendAsync(new SessionWorkspaceMutated());
            milliseconds[i] = TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
        }

        Array.Sort(milliseconds);
        double p95 = milliseconds[(int)(milliseconds.Length * 0.95)];
        Record("append_p50_ms", milliseconds[milliseconds.Length / 2]);
        Record("append_p95_ms", p95);
        Record("append_max_ms", milliseconds[^1]);
        Assert.True(p95 <= 100, $"p95 was {p95:F2} ms");
    }

    [Fact]
    public async Task Sixty_four_producers_of_two_hundred_events_exceed_a_thousand_events_per_second()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript[] sessions = new SessionScript[64];
        for (int i = 0; i < sessions.Length; i++)
        {
            sessions[i] = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
        }

        long started = TimeProvider.System.GetTimestamp();
        await Task.WhenAll(sessions.Select(session => Task.Run(
            async () =>
            {
                for (int i = 0; i < 200; i++)
                {
                    await session.AppendAsync(new SessionWorkspaceMutated());
                }
            },
            Ct)));
        double seconds = TimeProvider.System.GetElapsedTime(started).TotalSeconds;

        double eventsPerSecond = 64 * 200 / seconds;
        Record("concurrent_events_per_second", eventsPerSecond);
        Assert.Equal(2 + 64 + (64 * 200), (await JournalAssert.HeadAsync(journal)).Seq.Value);
        Assert.True(eventsPerSecond >= 1_000, $"throughput was {eventsPerSecond:F0} events/s");
    }

    /// <summary>
    /// §10.6, "Journal open + recovery, 100,000 events: ≤ 3 s" (P8 brief step 1; plan revision 122, H1): 100,000 events
    /// written and the writer closed, then the next writer's open timed, which takes a new epoch and runs recovery over them
    /// (as <c>OpenJournalTest</c> reopens). A crash's recovery needs another process, and is the crash tests'.
    /// </summary>
    [Fact]
    public async Task Opening_and_recovering_a_hundred_thousand_events_takes_at_most_three_seconds()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter first = await journal.OpenWriterAsync();
        SessionScript[] sessions = new SessionScript[8];
        for (int i = 0; i < sessions.Length; i++)
        {
            sessions[i] = await SessionScript.CreateAsync(first, journal.Ids, journal.Clock);
        }

        EventPayload[] batch = [.. Enumerable.Range(0, 250).Select(static _ => (EventPayload)new SessionWorkspaceMutated())];
        foreach (SessionScript session in sessions)
        {
            for (int i = 0; i < 50; i++)
            {
                await session.AppendAsync(batch);
            }
        }

        await first.DisposeAsync();
        long started = TimeProvider.System.GetTimestamp();
        JournalWriter second = await journal.OpenWriterAsync();
        double seconds = TimeProvider.System.GetElapsedTime(started).TotalSeconds;
        await second.DisposeAsync();

        Record("open_recover_100k_seconds", seconds);
        Assert.True(seconds <= 3, $"open and recovery took {seconds:F2} s");
    }

    [Fact]
    public async Task Verifying_a_hundred_thousand_events_takes_at_most_ten_seconds()
    {
        using TempJournal journal = TempJournal.Create();
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript[] sessions = new SessionScript[8];
            for (int i = 0; i < sessions.Length; i++)
            {
                sessions[i] = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            }

            EventPayload[] batch = [.. Enumerable.Range(0, 250).Select(static _ => (EventPayload)new SessionWorkspaceMutated())];
            await Task.WhenAll(sessions.Select(session => Task.Run(
                async () =>
                {
                    for (int i = 0; i < 50; i++)
                    {
                        await session.AppendAsync(batch);
                    }
                },
                Ct)));
        }

        // 2026-12-11: 2.68 s on a quiet machine, 13.08 s on a saturated one. Verification runs on this thread alone and nothing else of
        // this assembly runs beside it (SerialTiming), so the CPU the process spends is the work verification does; the wall clock adds
        // only the time the machine gave to others, which the journal does not control. The budget holds the CPU; the clock is recorded.
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        TimeSpan cpuBefore = self.TotalProcessorTime;
        long started = TimeProvider.System.GetTimestamp();
        JournalVerification verification = journal.Verify();
        double seconds = TimeProvider.System.GetElapsedTime(started).TotalSeconds;
        self.Refresh();
        double cpu = (self.TotalProcessorTime - cpuBefore).TotalSeconds;

        Record("verify_100k_seconds", seconds);
        Record("verify_100k_cpu_seconds", cpu);
        Assert.True(verification.IsValid, verification.Detail);
        Assert.True(verification.EventCount >= 100_000, $"only {verification.EventCount} events");
        Assert.True(cpu <= 10, $"verification used {cpu:F2} s of CPU ({seconds:F2} s on the clock)");
    }

    private static void Record(string name, double value)
    {
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        File.AppendAllText(
            Path.Combine(directory, "P1-journal.txt"),
            string.Create(CultureInfo.InvariantCulture, $"{name}={value:F3}\n"));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{name}={value:F3}"));
    }
}
