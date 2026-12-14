using Ag1.Journal.Storage;
using Ag1.Journal.Tests.Support;
using Ag1.Journal.Verification;
using Ag1.Testing.Journals;
using FsCheck.Xunit;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Projection rebuild (AC-1.13): for 200 randomly generated valid event sequences from a fixed seed, the
/// projections rebuilt from <c>events</c> alone are row-for-row equal to the live projections.
/// </summary>
public sealed class RebuildEqualityTests
{
    private const string Replay = "(20261115,7919)";

    [Property(MaxTest = 200, Replay = Replay, Arbitrary = [typeof(WorkloadArbitrary)])]
    public async Task Projections_rebuilt_from_events_equal_the_live_projections(WorkloadCase workload)
    {
        using TempJournal journal = TempJournal.Create();
        await RandomWorkload.RunAsync(journal, (ulong)workload.Seed, workload.Steps);

        JournalVerification verification = JournalAssert.Valid(journal);
        Assert.Null(FirstDifference(journal));
        Assert.True(verification.EventCount >= workload.Steps / 2, $"seed {workload.Seed} produced only {verification.EventCount} events");
    }

    [Fact]
    public async Task A_workload_is_reproducible_from_its_seed()
    {
        using TempJournal first = TempJournal.Create();
        using TempJournal second = TempJournal.Create();

        await RandomWorkload.RunAsync(first, seed: 424_242, steps: 60);
        await RandomWorkload.RunAsync(second, seed: 424_242, steps: 60);

        Assert.Equal(await JournalAssert.HeadAsync(first), await JournalAssert.HeadAsync(second));
    }

    [Fact]
    public async Task Workloads_exercise_restarts_approvals_and_every_kind_of_table()
    {
        using TempJournal journal = TempJournal.Create();
        await RandomWorkload.RunAsync(journal, seed: 7, steps: 400);

        using JournalDatabase database = JournalDatabase.OpenForRead(journal.Paths);
        using var tables = new JournalTables(database);
        Assert.True(tables.Epochs.ListAll().Count > 3);
        Assert.True(tables.Sessions.ListAll().Count > 1);
        Assert.True(tables.Operations.ListAll().Count > 20);
        Assert.NotEmpty(tables.Approvals.ListAll());
        Assert.NotEmpty(tables.Tickets.ListAll());
        JournalAssert.Valid(journal);
    }

    /// <summary>Rebuilds the projections with the production rebuilder and compares them with the stored ones, row for row.</summary>
    private static string? FirstDifference(TempJournal journal)
    {
        using JournalDatabase database = JournalDatabase.OpenForRead(journal.Paths);
        using var tables = new JournalTables(database);
        using var rebuilder = new ProjectionRebuilder();
        long next = 1;
        while (true)
        {
            List<StoredEvent> page = tables.Events.Read(next, 500);
            foreach (StoredEvent row in page)
            {
                rebuilder.Apply(row);
            }

            next += page.Count;
            if (page.Count < 500)
            {
                return rebuilder.FirstDifference(tables);
            }
        }
    }
}
