using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Recovery;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Storage;
using Ag1.Journal.Verification;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Writing;

/// <summary>
/// Everything the journal task does with the one read-write connection of one epoch (design spec CO-1): opening and
/// recovering, processing queued requests in group transactions, and closing. The lock that makes it the only writer is
/// held by its <see cref="JournalWriter"/>, which may open a new core on the next epoch after this one faults. Not
/// thread-safe by design - it is only ever called from the journal task.
/// </summary>
internal sealed class WriterCore
{
    private const int SqliteCorrupt = 11;
    private const int SqliteConstraint = 19;
    private const int SqliteNotADatabase = 26;
    private const int SqliteConstraintPrimaryKey = 1555;
    private const int SqliteConstraintUnique = 2067;
    private const int SqliteConstraintRowId = 2579;

    private readonly JournalTables _tables;
    private readonly EventAppender _appender;
    private readonly TimeProvider _time;
    private readonly IIdSource _ids;
    private DateTimeOffset _lastStamp;

    private WriterCore(JournalTables tables, EventAppender appender, TimeProvider time, IIdSource ids, RecoveryCounts recovery, DateTimeOffset lastStamp)
    {
        _tables = tables;
        _appender = appender;
        _time = time;
        _ids = ids;
        _lastStamp = lastStamp;
        Recovery = recovery;
    }

    /// <summary>The epoch this writer opened.</summary>
    public Epoch Epoch => _appender.Epoch;

    /// <summary>What recovery made terminal when this writer opened.</summary>
    public RecoveryCounts Recovery { get; }

    /// <summary>The upgrade of the schema this open made; null when it made none.</summary>
    public JournalUpgrade? Upgrade { get; private init; }

    /// <summary>Set once, never cleared: after it, every request fails and nothing is written (the Faulted latch).</summary>
    public JournalException? Fault { get; private set; }

    /// <summary>
    /// Opens the journal for writing on the next epoch: schema and integrity checks, the tail of the hash chain, then the
    /// recovery transaction (§7.4 steps 2 to 5). The caller already holds the journal's lock.
    /// </summary>
    /// <param name="paths">The journal's files.</param>
    /// <param name="options">What the new epoch records about its writer.</param>
    /// <param name="time">The clock; every stamp is at least the head event's (audit J8).</param>
    /// <param name="ids">The identifiers of the events recovery appends.</param>
    /// <param name="seams">The observers tests give; the lock in it is not used here.</param>
    /// <param name="sweepStaging">Whether to remove unfinished blob puts: on a process's first open only (audit J6).</param>
    public static WriterCore Open(JournalPaths paths, JournalOptions options, TimeProvider time, IIdSource ids, WriterSeams seams, bool sweepStaging)
    {
        JournalDatabase? database = null;
        JournalTables? tables = null;
        try
        {
            database = JournalDatabase.OpenForWrite(paths);
            JournalUpgrade? upgrade = WriterOpening.Prepare(database, paths, time, ids);
            tables = new JournalTables(database, paths);
            (Seq headSeq, Sha256Digest headHash, _) = database.ReadHead();
            ChainWalker.RequireIntactTail(tables.Events, WriterOpening.TailStart(tables), headSeq, headHash);
            if (sweepStaging)
            {
                WriterOpening.SweepStaging(paths);
            }

            var appender = new EventAppender(tables, seams.Append);
            DateTimeOffset now = Later(time.GetUtcNow(), WriterOpening.HeadStamp(tables, headSeq));
            RecoveryCounts recovery = RecoveryRunner.Run(tables, appender, options, ids, now, seams.Recovery);
            Directory.CreateDirectory(paths.Blobs);
            Directory.CreateDirectory(paths.Staging);
            return new WriterCore(tables, appender, time, ids, recovery, now) { Upgrade = upgrade };
        }
        catch (SqliteException error)
        {
            Release(tables, database);
            throw error.SqliteErrorCode switch
            {
                SqliteNotADatabase => new JournalException(ErrorCodes.NotAJournal, $"'{paths.Database}' is not a SQLite database.", error),
                SqliteCorrupt => new JournalException(ErrorCodes.QuickCheckFailed, $"SQLite reports that the journal file is damaged ({SqliteFailure.Codes(error)}): {error.Message}", error),
                _ => new JournalException(ErrorCodes.JournalStorageFailure, $"The journal could not be opened ({SqliteFailure.Codes(error)}).", error),
            };
        }
        catch
        {
            Release(tables, database);
            throw;
        }
    }

    /// <summary>
    /// Processes up to 64 queued requests in one transaction (design spec §7.3.2). A failure that concerns one
    /// request undoes and fails that request; a fencing or storage failure rolls everything back, fails every request
    /// and latches the fault.
    /// </summary>
    public void Process(IReadOnlyList<WriterRequest> requests)
    {
        if (Fault is { } latched)
        {
            FailAll(requests, latched);
            return;
        }

        var answers = new List<Action>(requests.Count);
        try
        {
            _tables.Database.Begin();
            if (!EpochIsOurs())
            {
                throw new JournalException(ErrorCodes.JournalFenced, $"A writer epoch newer than {Epoch} exists; this writer can never append again.");
            }

            foreach (WriterRequest request in requests)
            {
                answers.Add(ExecuteIsolated(request));
            }

            _appender.WriteHead();
            _tables.Database.Commit();
            _appender.Confirm();
        }
        catch (Exception error) when (LatchFault(error))
        {
            FailAll(requests, Fault!);
            return;
        }

        // Acknowledgement only after the commit: observing an in-memory event is not an acknowledgement.
        foreach (Action answer in answers)
        {
            answer();
        }
    }

    /// <summary>Clean shutdown: record that the epoch closed, checkpoint the WAL, release the connection.</summary>
    public void Close()
    {
        try
        {
            if (Fault is null && AppendEpochClosed())
            {
                _tables.Database.Checkpoint();
            }
        }
        finally
        {
            Release(_tables, _tables.Database);
        }
    }

    /// <summary>Releases the connection of a faulted writer without writing anything: its epoch stays open, to be fenced by the next.</summary>
    public void Abandon() => Release(_tables, _tables.Database);

    private static void Release(JournalTables? tables, JournalDatabase? database)
    {
        tables?.Dispose();
        database?.Dispose();
    }

    private static DateTimeOffset Later(DateTimeOffset one, DateTimeOffset other) => one >= other ? one : other;

    /// <summary>A unique or primary-key violation: an identifier that must be unique was used twice (audit J14).</summary>
    private static bool IsDuplicate(SqliteException error) =>
        error.SqliteExtendedErrorCode is SqliteConstraintPrimaryKey or SqliteConstraintUnique or SqliteConstraintRowId;

    /// <summary>
    /// A failure that belongs to the request that raised it: anything but SQLite's own, which is the storage's
    /// (§7.3.2 step 5), and the runtime's that leave the process unable to go on.
    /// </summary>
    private static bool BelongsToRequest(Exception error) =>
        error is not (SqliteException or OutOfMemoryException or InsufficientExecutionStackException);

    private static void FailAll(IReadOnlyList<WriterRequest> requests, JournalException fault)
    {
        foreach (WriterRequest request in requests)
        {
            request.Fail(new JournalException(fault.Code, fault.Message, fault));
        }
    }

    /// <summary>The time stamped on the next batch: the clock, but never earlier than the last stamp (audit J8).</summary>
    private DateTimeOffset Stamp() => _lastStamp = Later(_time.GetUtcNow(), _lastStamp);

    /// <summary>The fencing check: the epoch in <c>meta</c> must still be the one this writer opened.</summary>
    private bool EpochIsOurs() =>
        string.Equals(_tables.Database.GetMeta(MetaKeys.Epoch), Epoch.Value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>
    /// Runs one request inside a savepoint and returns how to answer it once the transaction has committed. A failure of
    /// the request alone - a refusal, a duplicate key, another constraint, or an unexpected error in a projection rule
    /// (audit J4) - undoes it to its savepoint and fails it; the other requests of the transaction go on. A failure of
    /// SQLite itself is the storage's: it reaches <see cref="Process"/>, which latches the fault.
    /// </summary>
    private Action ExecuteIsolated(WriterRequest request)
    {
        (long Seq, Sha256Digest Hash) mark = _appender.Mark();
        _tables.Database.SaveRequest();
        try
        {
            Action answer = Execute(request);
            _tables.Database.ReleaseRequest();
            return answer;
        }
        catch (Ag1Exception error)
        {
            Undo(mark);
            return () => request.Fail(error);
        }
        catch (SqliteException error) when (error.SqliteErrorCode == SqliteConstraint)
        {
            Undo(mark);
            JournalException refused = IsDuplicate(error)
                ? new JournalException(ErrorCodes.EntityAlreadyExists, "An identifier that must be unique was used twice.", error)
                : new JournalException(ErrorCodes.PreconditionViolated, $"The request breaks a rule of the journal's tables ({SqliteFailure.Codes(error)}): {error.Message}", error);
            return () => request.Fail(refused);
        }
        catch (Exception error) when (BelongsToRequest(error))
        {
            Undo(mark);
            var failed = new JournalException(
                ErrorCodes.Unspecified,
                $"The journal could not apply the request ({error.GetType().Name}: {error.Message}); nothing of it was written, and the journal goes on.",
                error);
            return () => request.Fail(failed);
        }
    }

    private void Undo((long Seq, Sha256Digest Hash) mark)
    {
        _tables.Database.RollbackRequest();
        _tables.Database.ReleaseRequest();
        _appender.Restore(mark);
    }

    private Action Execute(WriterRequest request)
    {
        switch (request)
        {
            case AppendRequest append:
                AppendReceipt receipt = Append(append.Batch);
                return () => append.Completion.TrySetResult(receipt);
            case BlobIndexRequest index:
                _tables.Blobs.Index(index.Digest, index.Size, Stamp());
                return () => index.Completion.TrySetResult(true);
            case SecretRequest secret:
                bool existed = ChangeSecret(secret);
                return () => secret.Completion.TrySetResult(existed);
            default:
                throw new JournalException(ErrorCodes.BatchInvalid, "Unknown journal request.");
        }
    }

    /// <summary>Puts or removes the vault's row and records the change on the journal stream, which only the journal writes.</summary>
    private bool ChangeSecret(SecretRequest secret)
    {
        DateTimeOffset now = Stamp();
        bool existed = secret.Ciphertext is { } ciphertext
            ? _tables.Secrets.Put(secret.Change.Kind, secret.Change.Name, ciphertext, now)
            : _tables.Secrets.Delete(secret.Change.Kind, secret.Change.Name);
        EventPayload record = secret.Change.Fingerprint is { } fingerprint
            ? new SecretSet(secret.Change.Kind, secret.Change.Name, fingerprint)
            : new SecretDeleted(secret.Change.Kind, secret.Change.Name);
        _appender.Append(StreamId.Journal, expected: null, [EventRegistry.CreateEvent(secret.Change.Id, record)], now);
        return existed;
    }

    private AppendReceipt Append(AppendBatch batch)
    {
        if (batch.Events is null)
        {
            throw new JournalException(ErrorCodes.BatchInvalid, "A batch must have events.");
        }

        // The journal stream carries epoch and recovery events, which only the journal itself writes.
        return batch.Stream.Kind != StreamKind.Journal
            ? _appender.Append(batch.Stream, batch.Expected, batch.Events, Stamp())
            : throw new JournalException(ErrorCodes.BatchInvalid, "The journal stream is written only by the journal itself.");
    }

    /// <summary>Appends <c>journal.epoch_closed</c>. Returns false when a newer epoch exists, in which case nothing is written.</summary>
    private bool AppendEpochClosed()
    {
        JournalDatabase database = _tables.Database;
        database.Begin();
        try
        {
            if (!EpochIsOurs())
            {
                database.Rollback();
                return false;
            }

            DateTimeOffset now = Stamp();
            AppendReceipt receipt = _appender.Append(
                StreamId.Journal,
                expected: null,
                [EventRegistry.CreateEvent(EventId.New(_ids), new EpochClosed(Epoch.Value))],
                now);
            _tables.Epochs.TryEnd(Epoch, EpochState.Closed, now, receipt.LastSeq);
            _appender.WriteHead();
            database.Commit();
            _appender.Confirm();
            return true;
        }
        catch
        {
            database.Rollback();
            _appender.Discard();
            throw;
        }
    }

    /// <summary>Rolls back, latches the fault for this epoch, and reports true so the caller's filter takes the exception.</summary>
    private bool LatchFault(Exception error)
    {
        try
        {
            _tables.Database.Rollback();
        }
        catch (SqliteException)
        {
            // The connection is already unusable; the latch below is what protects the journal.
        }

        _appender.Discard();
        Fault = error as JournalException is { } journal && journal.Code == ErrorCodes.JournalFenced
            ? journal
            : new JournalException(ErrorCodes.JournalStorageFailure, $"The journal failed while writing in epoch {Epoch} ({Describe(error)}); this epoch writes nothing more.", error);
        return true;
    }

    private static string Describe(Exception error) => error is SqliteException sqlite ? $"{SqliteFailure.Codes(sqlite)}: {sqlite.Message}" : $"{error.GetType().Name}: {error.Message}";
}
