using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// A journal that fails its integrity check when it is opened is not lost to its owner (audit J1; design spec §7.4
/// step 2, "failure → Integrity, read-only"): it is held as its writer would hold it and served read-only, and every
/// write is refused with one code whose message says what is wrong and how to repair it.
/// </summary>
public sealed class ReadOnlyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_journal_whose_chain_is_broken_is_held_and_served_read_only_with_what_is_wrong_and_how_to_repair_it()
    {
        using TempJournal journal = TempJournal.Create();
        SessionScript session;
        BlobReference blob;
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            session = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            await session.AppendAsync(new SessionWorkspaceMutated());
            blob = await writer.Blobs.PutAsync(new MemoryStream(Encoding.UTF8.GetBytes("still readable")), Ct);
        }

        JournalHead head = await JournalAssert.HeadAsync(journal);
        using (var tamper = new Tamper(journal))
        {
            tamper.FlipByte(head.Seq.Value - 1, Tamper.Column.Payload, 0);
        }

        JournalException refused = await Assert.ThrowsAsync<JournalException>(() => journal.OpenWriterAsync());
        Assert.True(SqliteJournal.CanOpenReadOnly(refused));

        await using JournalWriter readOnly = await journal.OpenReadOnlyAsync(refused);

        JournalException fault = readOnly.Fault!;
        Assert.Equal(ErrorCodes.JournalReadOnly, fault.Code);
        Assert.Equal(ErrorClass.Integrity, fault.Class);
        Assert.Same(refused, fault.InnerException);
        Assert.Contains(ErrorCodes.HashChainBroken.Value, fault.Message, StringComparison.Ordinal);
        Assert.Contains("ag1s-journal salvage", fault.Message, StringComparison.Ordinal);
        Assert.Equal(head.Epoch, readOnly.Epoch);
        Assert.Same(fault, await readOnly.WaitForFaultAsync(Ct));

        // Reads, blobs included, answer; writes are refused at once; nobody else can write either.
        Assert.NotNull(await readOnly.Reader.FindSessionAsync(session.SessionId, Ct));
        Assert.True(await readOnly.Blobs.ExistsAsync(blob.Digest, Ct));
        JournalException write = await Assert.ThrowsAsync<JournalException>(() => session.ContinueWith(readOnly).AppendAsync(new SessionWorkspaceMutated()));
        Assert.Equal(ErrorCodes.JournalReadOnly, write.Code);
        Assert.Equal(ErrorCodes.JournalLocked, (await Assert.ThrowsAsync<JournalException>(() => journal.OpenWriterAsync())).Code);

        // A reopen checks again and finds the same damage.
        Assert.Equal(ErrorCodes.JournalReadOnly, (await Assert.ThrowsAsync<JournalException>(() => readOnly.ReopenAsync(Ct))).Code);
        Assert.Equal(head, await JournalAssert.HeadAsync(journal));
    }

    [Fact]
    public async Task A_journal_another_writer_holds_is_not_served_read_only()
    {
        using TempJournal journal = TempJournal.Create();
        await using JournalWriter writer = await journal.OpenWriterAsync();

        JournalException locked = await Assert.ThrowsAsync<JournalException>(() => journal.OpenWriterAsync());

        Assert.False(SqliteJournal.CanOpenReadOnly(locked));
        Assert.Equal(ErrorCodes.JournalLocked, (await Assert.ThrowsAsync<JournalException>(() => journal.OpenReadOnlyAsync(locked))).Code);
    }
}
