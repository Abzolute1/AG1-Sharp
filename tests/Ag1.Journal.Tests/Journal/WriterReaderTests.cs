using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// The writer's reader (design spec CO-6, P1.4 item 8, revision 11, row S-P1-21): each query is queued like a
/// write and runs on the journal task, on a read-only connection the task owns, once the write batch it was taken
/// with has committed.
/// </summary>
public sealed class WriterReaderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_read_queued_behind_a_write_sees_the_write()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);

        for (int i = 0; i < 20; i++)
        {
            // Queued and not awaited: the reads go into the queue behind it.
            Task<AppendReceipt> append = writer.AppendAsync(new AppendBatch(session.Stream, session.Version, session.Events(Proposal(journal))), Ct).AsTask();
            JournalHead head = await writer.Reader.GetHeadAsync(Ct);
            StreamVersion version = await writer.Reader.GetStreamVersionAsync(session.Stream, Ct);

            AppendReceipt receipt = await append;
            Assert.Equal(receipt.LastSeq, head.Seq);
            Assert.Equal(receipt.NewVersion, version);
            session.Version = receipt.NewVersion;
        }

        Assert.Equal(await JournalAssert.HeadAsync(journal), await writer.Reader.GetHeadAsync(Ct));
    }

    [Fact]
    public async Task The_reader_of_a_fenced_writer_goes_on_answering_with_what_is_committed()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter stale = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(stale, journal.Ids, journal.Clock);
        await using JournalWriter current = await journal.OpenWriterBypassingLockAsync();
        JournalException fenced = await Assert.ThrowsAsync<JournalException>(() => session.ProposeAsync());
        Assert.Equal(ErrorCodes.JournalFenced, fenced.Code);

        JournalHead head = await stale.Reader.GetHeadAsync(Ct);

        Assert.Equal(current.Epoch, head.Epoch);
        Assert.Equal(await JournalAssert.HeadAsync(journal), head);
        await stale.DisposeAsync();
    }

    [Fact]
    public async Task The_journal_tasks_read_connection_cannot_write()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();

        JournalException refused = await Assert.ThrowsAsync<JournalException>(async () => await writer.ReadAsync(
            static tables =>
            {
                tables.Database.SetMeta("read_probe", "written");
                return 0;
            },
            Ct));

        Assert.Equal(ErrorCodes.JournalUnreadable, refused.Code);
        Assert.Null(await writer.ReadAsync(static tables => tables.Database.GetMeta("read_probe"), Ct));
    }

    [Fact]
    public async Task A_query_that_fails_fails_only_its_caller()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);

        InvalidOperationException failed = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await writer.ReadAsync<int>(static _ => throw new InvalidOperationException("the query failed"), Ct));

        Assert.Equal("the query failed", failed.Message);
        await session.ProposeAsync();
        Assert.Equal(await JournalAssert.HeadAsync(journal), await writer.Reader.GetHeadAsync(Ct));
    }

    [Fact]
    public async Task A_read_whose_caller_has_given_up_is_not_answered_with_a_result()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await writer.Reader.GetHeadAsync(cancelled.Token));
        Assert.Equal(await JournalAssert.HeadAsync(journal), await writer.Reader.GetHeadAsync(Ct));
    }

    [Fact]
    public async Task Reads_queued_before_the_writer_closes_are_answered_and_later_ones_are_refused()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter writer = await journal.OpenWriterAsync();
        Task<JournalHead>[] queued = [.. Enumerable.Range(0, 200).Select(_ => writer.Reader.GetHeadAsync(Ct).AsTask())];

        await writer.DisposeAsync();
        JournalHead[] heads = await Task.WhenAll(queued);

        Assert.Single(heads.Distinct());
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await writer.Reader.GetHeadAsync(Ct));

        // The read connection closed before the writer's, so the clean close still leaves no write-ahead log.
        Assert.False(File.Exists(journal.Paths.Database + "-wal"));
        Assert.False(File.Exists(journal.Paths.Database + "-shm"));
    }

    private static OpProposed Proposal(TempJournal journal)
    {
        OperationId operation = OperationId.New(journal.Ids);
        return new OpProposed(operation, "tool", Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes("key " + operation)), SessionScript.DefaultAction);
    }
}
