using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Fencing;

/// <summary>
/// What stops the writer for good (design spec §7.2 rule 5, §7.3.2 steps 3 and 5; register row S-P1-08): a writer
/// that is fenced or whose storage fails latches and writes nothing more; an error that concerns one request,
/// whatever its class, fails that request and nothing else.
/// </summary>
public sealed class FaultLatchTests : OpenJournalTest
{
    private static readonly Sha256Digest Key = Sha256Digest.Compute("latch key"u8);

    [Fact]
    public async Task An_integrity_error_of_one_request_fails_that_request_and_the_writer_goes_on()
    {
        await Session.AppendAsync(new OpProposed(OperationId.New(Journal.Ids), "tool", Key, SessionScript.DefaultAction));
        Ag1Exception refused = await RejectedAsync(
            ErrorCodes.IdempotencyMismatch,
            new OpProposed(OperationId.New(Journal.Ids), "tool", Key, Sha256Digest.Compute("another action"u8)));

        OperationId next = await Session.ProposeAsync();

        Assert.Equal(ErrorClass.Integrity, refused.Class);
        Assert.NotNull(await OperationAsync(next));
        JournalAssert.Valid(Journal);
    }

    [Fact]
    public async Task A_storage_failure_latches_the_writer_and_nothing_is_written_after_it()
    {
        await Session.ProposeAsync();
        JournalHead before = await JournalAssert.HeadAsync(Journal);
        JournalException failed;

        // Another connection holds the database's write lock past the writer's busy timeout: its transaction cannot
        // begin, which is a failure of the storage, not of a request (§7.3.2 step 5).
        await using (var holder = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Journal.Paths.Database, Pooling = false }.ToString()))
        {
            await holder.OpenAsync(Ct);
            await using SqliteCommand begin = holder.CreateCommand();
            begin.CommandText = "BEGIN IMMEDIATE;";
            await begin.ExecuteNonQueryAsync(Ct);
            failed = await Assert.ThrowsAsync<JournalException>(() => Session.ProposeAsync());
            Assert.Equal(ErrorCodes.JournalStorageFailure, failed.Code);
            begin.CommandText = "ROLLBACK;";
            await begin.ExecuteNonQueryAsync(Ct);
        }

        // The storage is usable again, but this writer never writes again: every later request is failed with the
        // fault that was latched, not by a new attempt.
        JournalException latched = await Assert.ThrowsAsync<JournalException>(() => Session.ProposeAsync());
        Assert.Equal(ErrorCodes.JournalStorageFailure, latched.Code);
        Assert.NotNull(failed.InnerException);
        Assert.Same(failed.InnerException, latched.InnerException);
        Assert.Equal(before, await JournalAssert.HeadAsync(Journal));
    }
}
