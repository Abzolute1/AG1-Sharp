using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Storage;
using Ag1.Journal.Writing;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Verification;

/// <summary>
/// Rebuilds a damaged journal (audit J1), holding its writer lock throughout. The events are read in order and checked
/// as verification checks them - link, stream sequence, rule - up to the first that fails or cannot be read; an epoch at
/// the end whose recovery transaction is not all there is left out whole. Those events are copied into a new database
/// exactly as stored (sequence numbers, epochs, times and hashes, so the hash chain still verifies), every projection is
/// rebuilt from them by the same rules the writer used, and the blob index and the vault's rows are copied where their
/// content still checks. The new file is verified with the journal's blobs; only then is the damaged database moved to
/// <see cref="JournalPaths.Backups"/> as <c>damaged-&lt;UTC time&gt;.db</c> and the new one put in its place. The next
/// writer recovers on a new epoch as after any crash. Nothing is deleted but the building folder salvage made.
/// </summary>
internal static class JournalSalvager
{
    private const int PageSize = 2048;

    public static JournalSalvage Salvage(JournalPaths paths, TimeProvider time, IIdSource ids, CancellationToken cancellationToken)
    {
        using JournalLock held = JournalLock.Acquire(paths, Environment.ProcessId);
        JournalVerification before = JournalVerifier.Verify(paths, cancellationToken);
        if (before.IsValid)
        {
            return new JournalSalvage(Salvaged: false, before.EventCount, before.HeadSeq.Value, FirstBadSeq: null, Problem: null, DamagedCopy: null);
        }

        string problem = $"{before.FailureCode}: {before.Detail}";
        string stamp = string.Create(CultureInfo.InvariantCulture, $"{time.GetUtcNow().UtcDateTime:yyyyMMdd'T'HHmmssfffffff'Z'}");
        var building = new JournalPaths(Path.Combine(paths.Directory, "salvage-" + stamp));
        try
        {
            Scan scan;
            SalvageSideTables.Copied copied;
            using (JournalDatabase damaged = JournalDatabase.OpenForRead(paths))
            {
                RequireReadable(damaged);
                scan = FindCut(damaged, cancellationToken);
                copied = Build(damaged, paths, building, scan, time, ids, cancellationToken);
            }

            JournalVerification built = JournalVerifier.Verify(new JournalPaths(paths.Directory, building.Database), cancellationToken);
            if (!built.IsValid)
            {
                throw new JournalException(built.FailureCode ?? ErrorCodes.ProjectionMismatch, $"The rebuilt journal does not verify, so nothing was changed: {built.Detail}");
            }

            string damagedCopy = SwapIn(paths, building, stamp);
            return new JournalSalvage(Salvaged: true, scan.Cut, scan.Recorded, scan.FirstBad ?? before.FirstBadSeq, problem, damagedCopy)
            {
                BlobsIndexed = copied.BlobsIndexed,
                BlobsLost = copied.BlobsLost,
                SecretsKept = copied.SecretsKept,
                SecretsLost = copied.SecretsLost,
            };
        }
        catch (SqliteException error)
        {
            throw new JournalException(ErrorCodes.JournalUnreadable, $"The journal at '{paths.Directory}' could not be salvaged ({SqliteFailure.Codes(error)}): {error.Message} Nothing was changed.", error);
        }
        finally
        {
            if (Directory.Exists(building.Directory))
            {
                Directory.Delete(building.Directory, recursive: true);
            }
        }
    }

    /// <summary>The damaged file must be a journal of a schema this build knows; anything else is not salvaged.</summary>
    private static void RequireReadable(JournalDatabase damaged)
    {
        if (!damaged.HasAnyTable() || damaged.ReadApplicationId() != JournalSchema.ApplicationId || damaged.ReadUserVersion() < 1)
        {
            throw new JournalException(ErrorCodes.NotAJournal, "The file is not an AG1 Sharp journal, so nothing can be salvaged from it. Nothing was changed.");
        }

        if (damaged.ReadUserVersion() > JournalSchema.Version)
        {
            throw new JournalException(ErrorCodes.JournalSchemaTooNew, "A newer AG1 Sharp wrote this journal: salvage it with that version. Nothing was changed.");
        }
    }

    /// <summary>The first pass: how many events can be kept, and why the rest cannot.</summary>
    private static Scan FindCut(JournalDatabase damaged, CancellationToken cancellationToken)
    {
        using var tables = new JournalTables(damaged);
        using var rebuilder = new ProjectionRebuilder();
        var streamVersions = new Dictionary<string, long>(StringComparer.Ordinal);
        var firstOfEpoch = new Dictionary<int, long>();
        var recovered = new HashSet<int>();
        long expected = 1;
        Sha256Digest previous = Sha256Digest.Zero;
        Seq? firstBad = null;
        int lastEpoch = 0;
        int pageSize = PageSize;
        while (firstBad is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<StoredEvent> page;
            try
            {
                page = tables.Events.Read(expected, pageSize);
            }
            catch (SqliteException) when (pageSize > 1)
            {
                // A damaged page: go on one event at a time, to find the first event it holds.
                pageSize = 1;
                continue;
            }
            catch (SqliteException)
            {
                firstBad = new Seq(expected);
                break;
            }

            foreach (StoredEvent row in page)
            {
                if (JournalVerifier.CheckEvent(row, expected, previous, streamVersions, rebuilder) is not null)
                {
                    firstBad = new Seq(expected);
                    break;
                }

                firstOfEpoch.TryAdd(row.Epoch, row.Seq);
                lastEpoch = row.Epoch;
                if (string.Equals(row.Type, EventTypes.JournalRecoveryCompleted, StringComparison.Ordinal))
                {
                    recovered.Add(row.Epoch);
                }

                previous = new Sha256Digest(row.Hash);
                expected++;
            }

            if (page.Count < pageSize)
            {
                break;
            }
        }

        // An epoch at the end whose recovery did not commit whole is left out: no writer of it ever wrote.
        long cut = expected - 1;
        if (cut > 0 && !recovered.Contains(lastEpoch))
        {
            cut = firstOfEpoch[lastEpoch] - 1;
        }

        return new Scan(cut, firstBad, RecordedHead(damaged));
    }

    /// <summary>The second pass: a new journal with the first <see cref="Scan.Cut"/> events and the projections they imply.</summary>
    private static SalvageSideTables.Copied Build(JournalDatabase damaged, JournalPaths paths, JournalPaths building, Scan scan, TimeProvider time, IIdSource ids, CancellationToken cancellationToken)
    {
        using JournalDatabase database = JournalDatabase.OpenForWrite(building);
        WriterOpening.Create(database, time, ids);
        using var source = new JournalTables(damaged);
        using var target = new JournalTables(database);
        using var rebuilder = new ProjectionRebuilder(target);
        database.Begin();
        try
        {
            StoredEvent? last = null;
            long recoverySeq = 0;
            for (long next = 1; next <= scan.Cut;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (StoredEvent row in source.Events.Read(next, (int)Math.Min(PageSize, scan.Cut - next + 1)))
                {
                    target.Events.Insert(row);
                    rebuilder.Apply(row);
                    recoverySeq = string.Equals(row.Type, EventTypes.JournalRecoveryCompleted, StringComparison.Ordinal) ? row.Seq : recoverySeq;
                    last = row;
                    next = row.Seq + 1;
                }
            }

            CopyMeta(damaged, database, last, recoverySeq);
            SalvageSideTables.Copied copied = SalvageSideTables.Copy(damaged, database, paths, time.GetUtcNow(), cancellationToken);
            database.Commit();
            database.Checkpoint();
            return copied;
        }
        catch
        {
            database.Rollback();
            throw;
        }
    }

    private static void CopyMeta(JournalDatabase damaged, JournalDatabase database, StoredEvent? last, long recoverySeq)
    {
        foreach (string key in new[] { MetaKeys.JournalId, MetaKeys.CreatedUtc })
        {
            if (Readable(() => damaged.GetMeta(key)) is { } value)
            {
                database.SetMeta(key, value);
            }
        }

        database.SetMeta(MetaKeys.HeadSeq, (last?.Seq ?? 0).ToString(CultureInfo.InvariantCulture));
        database.SetMeta(MetaKeys.HeadHash, (last is null ? Sha256Digest.Zero : new Sha256Digest(last.Hash)).ToString());
        database.SetMeta(MetaKeys.Epoch, (last?.Epoch ?? 0).ToString(CultureInfo.InvariantCulture));
        if (recoverySeq > 0)
        {
            database.SetMeta(MetaKeys.RecoverySeq, recoverySeq.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Moves the damaged database, with its write-ahead files, into the backups and the rebuilt one into its place.</summary>
    private static string SwapIn(JournalPaths paths, JournalPaths building, string stamp)
    {
        Directory.CreateDirectory(paths.Backups);
        string damagedCopy = Path.Combine(paths.Backups, $"damaged-{stamp}.db");
        string[] suffixes = [string.Empty, "-wal", "-shm"];
        string[] moved = [.. suffixes.Where(suffix => File.Exists(paths.Database + suffix))];
        foreach (string suffix in moved)
        {
            File.Move(paths.Database + suffix, damagedCopy + suffix);
        }

        try
        {
            File.Move(building.Database, paths.Database);
        }
        catch
        {
            foreach (string suffix in moved)
            {
                File.Move(damagedCopy + suffix, paths.Database + suffix);
            }

            throw;
        }

        return damagedCopy;
    }

    private static long? RecordedHead(JournalDatabase damaged) =>
        Readable(() => damaged.GetMeta(MetaKeys.HeadSeq)) is { } text && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long head) ? head : null;

    private static string? Readable(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary>What the first pass found: how many events are kept, the first that is not, and the head the file recorded.</summary>
    private sealed record Scan(long Cut, Seq? FirstBad, long? Recorded);
}
