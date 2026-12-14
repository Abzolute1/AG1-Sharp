using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.CrashWriter;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.CrashTests.Support;
using Ag1.Journal.Rows;
using Ag1.Testing.Journals;

namespace Ag1.Journal.CrashTests.Crash;

/// <summary>
/// Crash durability (AC-1.14): 50 seeded iterations, 25 on a fresh journal and 25 on one with prior history, in
/// which a real writer process is killed with <c>Process.Kill()</c> after a seeded number of acknowledgements.
/// Afterwards every acknowledged event is present, the batch in flight is wholly present or wholly absent, and
/// verification passes. Reopening then shows the fencing of AC-1.15 after a real kill.
/// </summary>
public sealed class KillDurabilityTests
{
    private const int Iterations = 50;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<int, bool> Seeds =>
        new(Enumerable.Range(1, Iterations).Select(static seed => (seed, seed % 2 == 0)));

    [Fact]
    public void The_plan_has_fifty_iterations_half_of_them_with_prior_history()
    {
        Assert.Equal(Iterations, Seeds.Count);
        Assert.Equal(25, Enumerable.Range(1, Iterations).Count(static seed => seed % 2 == 0));
        Assert.Equal(Iterations, Enumerable.Range(1, Iterations).Select(KillPoint).Count(static k => k is >= 1 and <= 40));
        Assert.True(Enumerable.Range(1, Iterations).Select(KillPoint).Distinct().Count() > 15);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task Every_acknowledged_event_survives_a_kill_and_the_head_lies_on_a_batch_boundary(int seed, bool withHistory)
    {
        using TempJournal journal = TempJournal.Create();
        long historyEvents = withHistory ? await WriteHistoryAsync(journal, seed) : 0;
        string seedText = seed.ToString(CultureInfo.InvariantCulture);

        using CrashWriterProcess writer = CrashWriterProcess.Start("--dir", journal.Directory, "--seed", seedText);
        Assert.True(await writer.ReadAcknowledgementsAsync(KillPoint(seed)), "the writer stopped before the kill point");
        await writer.KillAsync();

        JournalVerification verification = journal.Verify();
        Assert.True(verification.IsValid, $"{verification.FailureCode} at {verification.FirstBadSeq}: {verification.Detail}");
        long head = verification.HeadSeq.Value;
        (SessionId session, long sessionCreatedSeq) = ParseSession(writer);

        // Opening appended journal.epoch_opened and journal.recovery_completed; the earlier session of the history was idle, so it was
        // not suspended (revision 145).
        Assert.Equal(historyEvents + 3, sessionCreatedSeq);

        // Every acknowledgement names the exact boundary the plan predicts, and none lies beyond the head.
        long boundary = sessionCreatedSeq;
        var boundaries = new HashSet<long> { boundary };
        foreach (Acknowledgement acknowledgement in writer.Acknowledgements)
        {
            boundary += CrashPlan.BatchSize(seed, acknowledgement.Iteration);
            boundaries.Add(boundary);
            Assert.Equal(boundary, acknowledgement.LastSeq);
            Assert.True(acknowledgement.LastSeq <= head, $"acknowledged seq {acknowledgement.LastSeq} is missing (head {head})");
        }

        Assert.True(writer.Acknowledgements.Count >= KillPoint(seed));
        Assert.Equal(Enumerable.Range(1, writer.Acknowledgements.Count), writer.Acknowledgements.Select(static a => a.Iteration));

        // The batch that was in flight when the process died is wholly present or wholly absent.
        long afterInFlight = boundary + CrashPlan.BatchSize(seed, writer.Acknowledgements.Count + 1);
        Assert.True(head == boundary || head == afterInFlight, $"head {head} is neither {boundary} nor {afterInFlight}");

        await AssertSessionMatchesHeadAsync(journal, session, sessionCreatedSeq, head);
        await AssertReopenFencesAsync(journal, session);
    }

    [Fact]
    public async Task A_run_that_exits_cleanly_leaves_a_closed_epoch_and_a_valid_journal()
    {
        using TempJournal journal = TempJournal.Create();

        using CrashWriterProcess writer = CrashWriterProcess.Start("--dir", journal.Directory, "--seed", "7", "--batches", "25", "--exit-clean");
        await writer.DrainAsync();

        Assert.Equal(0, writer.ExitCode);
        Assert.Equal(25, writer.Acknowledgements.Count);
        JournalVerification verification = journal.Verify();
        Assert.True(verification.IsValid, verification.Detail);
        await using JournalReader reader = journal.OpenReader();
        Assert.Equal(EpochState.Closed, Assert.Single(await reader.ListEpochsAsync(Ct)).State);
        Assert.Equal(writer.Acknowledgements[^1].LastSeq + 1, verification.HeadSeq.Value);
    }

    [Fact]
    public async Task A_run_that_ends_without_closing_leaves_an_open_epoch_that_the_next_writer_fences()
    {
        using TempJournal journal = TempJournal.Create();

        using CrashWriterProcess writer = CrashWriterProcess.Start("--dir", journal.Directory, "--seed", "9", "--batches", "5");
        await writer.DrainAsync();

        Assert.Equal(0, writer.ExitCode);
        Assert.Equal(writer.Acknowledgements[^1].LastSeq, journal.Verify().HeadSeq.Value);
        await using (JournalReader reader = journal.OpenReader())
        {
            Assert.Equal(EpochState.Open, Assert.Single(await reader.ListEpochsAsync(Ct)).State);
        }

        await AssertReopenFencesAsync(journal, ParseSession(writer).Session);
    }

    /// <summary>The seeded number of acknowledgements after which the writer is killed: 1 to 40.</summary>
    private static int KillPoint(int seed) =>
        1 + ((CrashPlan.BatchSize(seed, 1_000) - 1) * 5) + ((CrashPlan.BatchSize(seed, 2_000) - 1) % 5);

    /// <summary>Writes prior history with another process; every other history run is left unclosed.</summary>
    private static async Task<long> WriteHistoryAsync(TempJournal journal, int seed)
    {
        string batches = (10 + (seed % 7)).ToString(CultureInfo.InvariantCulture);
        string[] arguments = ["--dir", journal.Directory, "--seed", (seed + 1_000).ToString(CultureInfo.InvariantCulture), "--batches", batches];
        using CrashWriterProcess history = CrashWriterProcess.Start(seed % 4 == 0 ? [.. arguments, "--exit-clean"] : arguments);
        await history.DrainAsync();
        Assert.Equal(0, history.ExitCode);
        return journal.Verify().HeadSeq.Value;
    }

    private static (SessionId Session, long CreatedSeq) ParseSession(CrashWriterProcess writer)
    {
        string[] parts = writer.OtherLines.Single(static line => line.StartsWith("SESSION ", StringComparison.Ordinal)).Split(' ');
        return (SessionId.Parse(parts[1]), long.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    /// <summary>The events between the session's creation and the head are exactly the writer's mutations, and the projection counted them all.</summary>
    private static async Task AssertSessionMatchesHeadAsync(TempJournal journal, SessionId session, long sessionCreatedSeq, long head)
    {
        await using JournalReader reader = journal.OpenReader();
        long mutations = head - sessionCreatedSeq;
        SessionRow row = (await reader.FindSessionAsync(session, Ct))!;
        Assert.Equal(mutations, row.WorkspaceMutationSeq);
        Assert.Equal(new StreamVersion(mutations + 1), await reader.GetStreamVersionAsync(StreamId.ForSession(session), Ct));
        Assert.Equal(new Seq(head), row.LastSeq);
        if (mutations > 0)
        {
            JournalEvent last = (await reader.ReadAsync(new Seq(head), 1, Ct))[0];
            Assert.Equal(EventTypes.SessionWorkspaceMutated, last.Type);
            Assert.Equal(StreamId.ForSession(session), last.Stream);
        }
    }

    /// <summary>
    /// After a real kill, the next writer opens the next epoch and fences the dead one. The session only recorded workspace changes,
    /// with no operation, turn or approval in flight, so it stays active (revision 145).
    /// </summary>
    private static async Task AssertReopenFencesAsync(TempJournal journal, SessionId session)
    {
        Epoch dead;
        await using (JournalReader before = journal.OpenReader())
        {
            dead = (await before.GetHeadAsync(Ct)).Epoch;
        }

        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            Assert.Equal(dead.Next(), writer.Epoch);
            Assert.Equal(0, writer.Recovery.SessionsSuspended);
        }

        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<EpochRow> epochs = await reader.ListEpochsAsync(Ct);
        Assert.Equal(EpochState.Fenced, epochs.Single(e => e.Epoch == dead).State);
        Assert.Equal(SessionState.Active, (await reader.FindSessionAsync(session, Ct))!.State);
        JournalVerification verification = journal.Verify();
        Assert.True(verification.IsValid, verification.Detail);
    }
}
