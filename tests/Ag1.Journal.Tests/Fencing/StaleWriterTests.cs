using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Fencing;

/// <summary>
/// A stale writer cannot append (design spec SI-15, AC-1.16). Writer A stays open while writer B opens through
/// the test-only lock bypass and advances the epoch; A must fail on its next append, write nothing, and stay failed.
/// </summary>
public sealed class StaleWriterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_stale_writers_next_append_fails_with_journal_fenced_and_writes_nothing()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter stale = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(stale, journal.Ids, journal.Clock);
        await using JournalWriter current = await journal.OpenWriterBypassingLockAsync();
        JournalHead before = await JournalAssert.HeadAsync(journal);
        session.Version = new StreamVersion(2);

        JournalException error = await Assert.ThrowsAsync<JournalException>(() => session.AppendAsync(new SessionResumed()));

        Assert.Equal(ErrorCodes.JournalFenced, error.Code);
        Assert.Equal(ErrorClass.Fenced, error.Class);
        Assert.Equal(stale.Epoch.Next(), current.Epoch);
        Assert.Equal(before, await JournalAssert.HeadAsync(journal));
        JournalAssert.Valid(journal);
        await stale.DisposeAsync();
    }

    [Fact]
    public async Task Every_later_request_on_the_stale_writer_fails_immediately()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter stale = await journal.OpenWriterAsync();
        SessionScript session = await SessionScript.CreateAsync(stale, journal.Ids, journal.Clock);
        await using JournalWriter current = await journal.OpenWriterBypassingLockAsync();
        await Assert.ThrowsAsync<JournalException>(() => session.AppendAsync(new SessionResumed()));
        JournalHead before = await JournalAssert.HeadAsync(journal);

        for (int i = 0; i < 20; i++)
        {
            JournalException again = await Assert.ThrowsAsync<JournalException>(() => session.AppendAsync(new SessionResumed()));
            Assert.Equal(ErrorCodes.JournalFenced, again.Code);
        }

        using var content = new MemoryStream([1, 2, 3]);
        JournalException blob = await Assert.ThrowsAsync<JournalException>(async () => await stale.Blobs.PutAsync(content, Ct));
        Assert.Equal(ErrorCodes.JournalFenced, blob.Code);
        Assert.Equal(before, await JournalAssert.HeadAsync(journal));
        await stale.DisposeAsync();
    }

    [Fact]
    public async Task Disposing_a_fenced_writer_writes_nothing_and_does_not_disturb_the_current_one()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter stale = await journal.OpenWriterAsync();
        await using JournalWriter current = await journal.OpenWriterBypassingLockAsync();
        SessionScript session = await SessionScript.CreateAsync(current, journal.Ids, journal.Clock);
        JournalHead before = await JournalAssert.HeadAsync(journal);

        await stale.DisposeAsync();

        Assert.Equal(before, await JournalAssert.HeadAsync(journal));
        await using JournalReader reader = journal.OpenReader();
        IReadOnlyList<EpochRow> epochs = await reader.ListEpochsAsync(Ct);
        Assert.Equal([EpochState.Fenced, EpochState.Open], epochs.Select(static e => e.State));
        OperationId operation = await session.StartNewOperationAsync();
        Assert.Equal(OperationState.Started, (await reader.FindOperationAsync(operation, Ct))!.State);
        JournalAssert.Valid(journal);
    }

    [Fact]
    public async Task A_batch_queued_on_the_stale_writer_before_it_notices_is_also_refused()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter stale = await journal.OpenWriterAsync();
        SessionScript[] sessions =
        [
            await SessionScript.CreateAsync(stale, journal.Ids, journal.Clock),
            await SessionScript.CreateAsync(stale, journal.Ids, journal.Clock),
            await SessionScript.CreateAsync(stale, journal.Ids, journal.Clock),
        ];
        await using JournalWriter current = await journal.OpenWriterBypassingLockAsync();
        JournalHead before = await JournalAssert.HeadAsync(journal);

        Task<AppendReceipt>[] attempts = [.. sessions.Select(session =>
        {
            session.Version = new StreamVersion(2);
            return session.AppendAsync(new SessionResumed());
        })];

        foreach (Task<AppendReceipt> attempt in attempts)
        {
            JournalException error = await Assert.ThrowsAsync<JournalException>(() => attempt);
            Assert.Equal(ErrorCodes.JournalFenced, error.Code);
        }

        Assert.Equal(before, await JournalAssert.HeadAsync(journal));
        await stale.DisposeAsync();
    }

    [Fact]
    public async Task The_current_writer_is_fenced_in_turn_by_the_next_one()
    {
        using TempJournal journal = TempJournal.Create();
        JournalWriter first = await journal.OpenWriterAsync();
        JournalWriter second = await journal.OpenWriterBypassingLockAsync();
        SessionScript session = await SessionScript.CreateAsync(second, journal.Ids, journal.Clock);
        await using JournalWriter third = await journal.OpenWriterBypassingLockAsync();
        session.Version = new StreamVersion(2);

        JournalException error = await Assert.ThrowsAsync<JournalException>(() => session.AppendAsync(new SessionResumed()));

        Assert.Equal(ErrorCodes.JournalFenced, error.Code);
        Assert.Equal(new Epoch(3), third.Epoch);
        // The session was idle, so the third writer's recovery left it active (revision 145): it takes work at once.
        SessionScript live = session.ContinueWith(third);
        live.Version = new StreamVersion(1);
        await live.AppendAsync(new SessionWorkspaceMutated());
        JournalAssert.Valid(journal);
        await second.DisposeAsync();
        await first.DisposeAsync();
    }
}
