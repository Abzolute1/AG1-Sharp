using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// One writer per journal (design spec CO-1, AC-1.17). These tests take the lock from inside one process; the
/// same check across two processes is <c>Journal.LockTests</c> in the crash-test project.
/// </summary>
public sealed class LockTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_second_writer_fails_with_journal_locked_within_a_second()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        JournalHead before = await JournalAssert.HeadAsync(journal);
        long started = TimeProvider.System.GetTimestamp();

        JournalException error = await Assert.ThrowsAsync<JournalException>(() => journal.OpenWriterAsync());

        TimeSpan elapsed = TimeProvider.System.GetElapsedTime(started);
        Assert.Equal(ErrorCodes.JournalLocked, error.Code);
        Assert.Equal(ErrorClass.Conflict, error.Class);
        Assert.True(elapsed < TimeSpan.FromSeconds(1), $"took {elapsed}");
        Assert.Equal(before, await JournalAssert.HeadAsync(journal));
    }

    [Fact]
    public async Task A_reader_opens_beside_the_writer_and_sees_committed_events()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        await using JournalReader early = journal.OpenReader();
        await using JournalReader second = journal.OpenReader();
        SessionScript session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);

        AppendReceipt receipt = await session.AppendAsync(new SessionWorkspaceMutated());

        Assert.Equal(receipt.LastSeq, (await early.GetHeadAsync(Ct)).Seq);
        Assert.Equal(receipt.LastSeq, (await second.GetHeadAsync(Ct)).Seq);
        Assert.Equal(4, await early.CountEventsAsync(Ct));
        Assert.Equal(EventTypes.SessionWorkspaceMutated, (await second.ReadStreamAsync(session.Stream, new StreamVersion(1), 10, Ct))[0].Type);
    }

    [Fact]
    public async Task The_lock_is_released_by_a_clean_shutdown()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter first = await journal.OpenWriterAsync();
        await first.DisposeAsync();

        await using JournalWriter second = await journal.OpenWriterAsync();

        Assert.Equal(new Epoch(2), second.Epoch);
    }

    [Fact]
    public async Task A_failed_open_releases_the_lock()
    {
        using TempJournal journal = TempJournal.Create();
        await (await journal.OpenWriterAsync()).DisposeAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.OpenWriterFailingInRecoveryAsync(new InvalidOperationException("boom")));

        await using JournalWriter writer = await journal.OpenWriterAsync();
        Assert.Equal(new Epoch(2), writer.Epoch);
    }

    [Fact]
    public async Task A_reader_cannot_open_a_journal_that_does_not_exist()
    {
        using TempJournal journal = TempJournal.Create();

        JournalException error = Assert.Throws<JournalException>(() => journal.OpenReader());

        Assert.Equal(ErrorCodes.JournalUnreadable, error.Code);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Reader_page_sizes_are_bounded()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();
        await using JournalReader reader = journal.OpenReader();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await reader.ReadAsync(new Seq(1), 0, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await reader.ReadAsync(new Seq(1), JournalReader.MaxPageSize + 1, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await reader.ReadStreamAsync(StreamId.Journal, StreamVersion.Empty, 0, Ct));
        Assert.Equal(2, (await reader.ReadAsync(new Seq(1), JournalReader.MaxPageSize, Ct)).Count);
        Assert.Single(await reader.ReadStreamAsync(StreamId.Journal, new StreamVersion(1), 5, Ct));
    }
}
