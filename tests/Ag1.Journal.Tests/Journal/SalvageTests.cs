using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// <c>ag1s-journal salvage</c> (audit J1): a damaged journal is rebuilt from its events up to the first bad one, exactly as
/// they were stored, with its projections, blobs and vault values; the damaged file is kept; the result verifies and the
/// next writer recovers it as after a crash. A sound journal, or one a writer holds, is left as it is.
/// </summary>
public sealed class SalvageTests
{
    private static readonly byte[] Cipher = [1, 2, 3, 4, 5];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_journal_with_a_damaged_event_keeps_every_event_before_it_and_opens_again()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal);
        long bad = built.SecondEpochMutation;
        using (var tamper = new Tamper(journal))
        {
            tamper.FlipByte(bad, Tamper.Column.Payload, 0);
        }

        JournalSalvage salvage = SqliteJournal.Salvage(journal.Directory, journal.Clock, journal.Ids, Ct);

        Assert.True(salvage.Salvaged);
        Assert.Equal(bad - 1, salvage.EventsKept);
        Assert.Equal(new Seq(bad), salvage.FirstBadSeq);
        Assert.Equal(built.Head.Seq.Value, salvage.EventsRecorded);
        Assert.Contains(ErrorCodes.HashChainBroken.Value, salvage.Problem, StringComparison.Ordinal);
        Assert.True(File.Exists(salvage.DamagedCopy));
        Assert.Equal(Path.GetFullPath(journal.Paths.Backups), Path.GetDirectoryName(salvage.DamagedCopy));
        Assert.Equal(1, salvage.BlobsIndexed);
        Assert.Equal(1, salvage.SecretsKept);
        Assert.Equal(bad - 1, JournalAssert.Valid(journal).EventCount);

        await using JournalWriter writer = await journal.OpenWriterAsync();
        Assert.Equal(new Epoch(3), writer.Epoch);
        Assert.Equal(0, writer.Recovery.SessionsSuspended);
        IReadOnlyList<Rows.EpochRow> epochs = await writer.Reader.ListEpochsAsync(Ct);
        Assert.Equal([EpochState.Closed, EpochState.Fenced, EpochState.Open], epochs.Select(static e => e.State));
        Assert.Equal(Cipher, await ((ISecretCipherStore)writer).FindAsync("provider", "key", Ct));
        Assert.True(await writer.Blobs.ExistsAsync(built.Blob, Ct));
    }

    [Fact]
    public async Task An_epoch_whose_recovery_is_not_all_there_is_left_out_whole()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal);
        using (var tamper = new Tamper(journal))
        {
            tamper.FlipByte(built.SecondEpochOpened, Tamper.Column.Payload, 0);
        }

        JournalSalvage salvage = SqliteJournal.Salvage(journal.Directory, journal.Clock, journal.Ids, Ct);

        Assert.Equal(built.FirstEpochClosed, salvage.EventsKept);
        Assert.Equal(built.FirstEpochClosed, JournalAssert.Valid(journal).EventCount);
        await using JournalWriter writer = await journal.OpenWriterAsync();
        Assert.Equal(new Epoch(2), writer.Epoch);
        Assert.Equal([EpochState.Closed, EpochState.Open], (await writer.Reader.ListEpochsAsync(Ct)).Select(static e => e.State));
    }

    [Fact]
    public async Task A_damaged_page_and_a_damaged_blob_lose_no_event_and_only_that_blob()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal, blobs: 2);
        PageDamage.BreakRootPage(journal, "memory_docs");
        await File.WriteAllTextAsync(journal.Paths.BlobFile(built.Blob), "not what was stored", Ct);
        Assert.Equal(ErrorCodes.QuickCheckFailed, journal.Verify().FailureCode);

        JournalSalvage salvage = SqliteJournal.Salvage(journal.Directory, journal.Clock, journal.Ids, Ct);

        Assert.True(salvage.Salvaged);
        Assert.Equal(built.Head.Seq.Value, salvage.EventsKept);
        Assert.Null(salvage.FirstBadSeq);
        Assert.Equal(1, salvage.BlobsIndexed);
        Assert.Equal(1, salvage.BlobsLost);
        JournalVerification verified = JournalAssert.Valid(journal);
        Assert.Equal(built.Head.Seq.Value, verified.EventCount);
        Assert.Single(verified.OrphanBlobs);
    }

    [Fact]
    public async Task A_sound_journal_is_left_as_it_is_and_a_held_one_is_not_touched()
    {
        using TempJournal journal = TempJournal.Create();
        Built built = await BuildAsync(journal);

        JournalSalvage salvage = SqliteJournal.Salvage(journal.Directory, journal.Clock, journal.Ids, Ct);

        Assert.False(salvage.Salvaged);
        Assert.Equal(built.Head.Seq.Value, salvage.EventsKept);
        Assert.False(Directory.Exists(journal.Paths.Backups));
        await using JournalWriter writer = await journal.OpenWriterAsync();
        JournalHead head = await JournalAssert.HeadAsync(journal);
        Assert.Equal(ErrorCodes.JournalLocked, Assert.Throws<JournalException>(() => SqliteJournal.Salvage(journal.Directory, journal.Clock, journal.Ids, Ct)).Code);
        Assert.Equal(head, await JournalAssert.HeadAsync(journal));
    }

    /// <summary>Two epochs, each closed cleanly: a session, a mutation, a blob and a vault value in the first; mutations in the second.</summary>
    private static async Task<Built> BuildAsync(TempJournal journal, int blobs = 1)
    {
        SessionScript session;
        Sha256Digest blob = default;
        await using (JournalWriter first = await journal.OpenWriterAsync())
        {
            session = await SessionScript.CreateAsync(first, journal.Ids, journal.Clock);
            await session.AppendAsync(new SessionWorkspaceMutated());
            for (int index = 0; index < blobs; index++)
            {
                blob = (await first.Blobs.PutAsync(new MemoryStream(Encoding.UTF8.GetBytes($"blob {index}")), Ct)).Digest;
            }

            await ((ISecretCipherStore)first).SetAsync("provider", "key", Cipher, "a1b2c3d4", Ct);
        }

        long firstClosed = (await JournalAssert.HeadAsync(journal)).Seq.Value;
        await using (JournalWriter second = await journal.OpenWriterAsync())
        {
            session = session.ContinueWith(second);
            session.Version = await second.Reader.GetStreamVersionAsync(session.Stream, Ct);
            // The session was idle when the first writer closed, so it is still active (revision 145).
            await session.AppendAsync(new SessionWorkspaceMutated());
            await session.AppendAsync(new SessionWorkspaceMutated());
        }

        JournalHead head = await JournalAssert.HeadAsync(journal);
        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<JournalEvent> events = await reader.ReadAsync(new Seq(1), JournalReader.MaxPageSize, Ct);
        long opened = events.Single(static e => string.Equals(e.Type, EventTypes.JournalEpochOpened, StringComparison.Ordinal) && e.Epoch == new Epoch(2)).Seq.Value;
        long mutation = events.Last(static e => string.Equals(e.Type, EventTypes.SessionWorkspaceMutated, StringComparison.Ordinal)).Seq.Value;
        return new Built(head, firstClosed, opened, mutation, blob);
    }

    private sealed record Built(JournalHead Head, long FirstEpochClosed, long SecondEpochOpened, long SecondEpochMutation, Sha256Digest Blob);
}
