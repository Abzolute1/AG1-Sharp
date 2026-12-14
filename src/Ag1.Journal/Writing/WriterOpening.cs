using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Writing;

/// <summary>
/// The checks a writer makes before its recovery transaction (design spec §7.4 steps 2 and 3; audit J2 and J9):
/// the file is a journal this build can open; <c>PRAGMA quick_check</c> when the previous epoch did not end cleanly or
/// the schema is about to be upgraded, and always before the upgrade; a copy of the database before an upgrade; then
/// where the tail verification of the hash chain starts. A clean end is a <c>Closed</c> row for the epoch in
/// <c>meta</c>, which the closing writer sets in the transaction that appends <c>journal.epoch_closed</c>: a crash, a kill,
/// a storage fault or a fenced writer leaves the row <c>Open</c>, and the next open checks the file. A journal that ended
/// cleanly is checked by <c>ag1s-journal verify</c>, which runs the full check.
/// </summary>
internal static class WriterOpening
{
    /// <summary>Creates the schema in an empty database, or proves an existing one sound enough to open and upgrades it.</summary>
    /// <returns>The upgrade made, with the copy taken before it; null when none was made.</returns>
    public static JournalUpgrade? Prepare(JournalDatabase database, JournalPaths paths, TimeProvider time, IIdSource ids)
    {
        if (!database.HasAnyTable())
        {
            Create(database, time, ids);
            return null;
        }

        int version = database.ReadUserVersion();
        if (database.ReadApplicationId() != JournalSchema.ApplicationId || version < 1)
        {
            throw new JournalException(ErrorCodes.NotAJournal, "The database is not an AG1 Sharp journal.");
        }

        if (version > JournalSchema.Version)
        {
            throw new JournalException(
                ErrorCodes.JournalSchemaTooNew,
                string.Create(CultureInfo.InvariantCulture, $"The journal has schema version {version}; this build opens up to {JournalSchema.Version}. A newer AG1 Sharp wrote it."));
        }

        bool upgrading = version < JournalSchema.Version;
        if (upgrading || !EndedCleanly(database))
        {
            RequireSound(database);
        }

        if (!upgrading)
        {
            return null;
        }

        string backup = JournalBackups.TakeBeforeUpgrade(database, paths, version, time.GetUtcNow());
        Upgrade(database, version);
        return new JournalUpgrade(version, JournalSchema.Version, backup);
    }

    /// <summary>Where the tail verification starts: the last recovery's event, from <c>meta</c>; found by type once for a journal older than the key.</summary>
    public static long TailStart(JournalTables tables)
    {
        long recovery = tables.Database.GetMeta(MetaKeys.RecoverySeq) is { } recorded
            ? long.Parse(recorded, NumberStyles.None, CultureInfo.InvariantCulture)
            : tables.Events.LastSeqOfType(EventTypes.JournalRecoveryCompleted);
        return Math.Max(1, recovery);
    }

    /// <summary>The time stamped on the head event, or the earliest time when there is none: the floor of the writer's stamps (audit J8).</summary>
    public static DateTimeOffset HeadStamp(JournalTables tables, Seq headSeq) =>
        headSeq.Value > 0 && tables.Events.Read(headSeq.Value, 1) is [{ } head]
            ? UtcTimestamp.Parse(head.OccurredUtc)
            : DateTimeOffset.MinValue;

    /// <summary>
    /// Removes what a writer that ended without finishing a blob put left in <c>staging</c> (audit J6). Only the first
    /// open of a process calls it: a reopen after a fault would remove a put this process still has in flight.
    /// </summary>
    public static void SweepStaging(JournalPaths paths)
    {
        if (!Directory.Exists(paths.Staging))
        {
            return;
        }

        foreach (string staged in Directory.EnumerateFiles(paths.Staging, "*.tmp"))
        {
            try
            {
                File.Delete(staged);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A file another program holds open is left for the next open; staging is never read.
            }
        }
    }

    private static bool EndedCleanly(JournalDatabase database) =>
        database.GetMeta(MetaKeys.Epoch) is { } epoch
        && int.TryParse(epoch, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
        && database.EpochEndedCleanly(value);

    private static void RequireSound(JournalDatabase database)
    {
        if (database.QuickCheckProblem() is { } problem)
        {
            throw new JournalException(ErrorCodes.QuickCheckFailed, $"SQLite reports that the journal file is damaged: {problem}");
        }
    }

    /// <summary>Stamps an empty database as a journal of this build's schema, with no event and epoch 0.</summary>
    public static void Create(JournalDatabase database, TimeProvider time, IIdSource ids)
    {
        database.Begin();
        try
        {
            database.StampApplicationId();
            JournalSchema.CreateTables(database.Connection, database.Transaction);
            database.StampSchemaVersion();
            database.SetMeta(MetaKeys.JournalId, ids.Next().ToString("x32", CultureInfo.InvariantCulture));
            database.SetMeta(MetaKeys.Epoch, "0");
            database.SetMeta(MetaKeys.CreatedUtc, UtcTimestamp.ToText(time.GetUtcNow()));
            database.SetMeta(MetaKeys.HeadSeq, "0");
            database.SetMeta(MetaKeys.HeadHash, Sha256Digest.Zero.ToString());
            database.Commit();
        }
        catch
        {
            database.Rollback();
            throw;
        }
    }

    /// <summary>
    /// Brings a journal of an earlier schema version to this build's version, in one transaction. Migrations only
    /// add tables, so no event and no existing projection row changes.
    /// </summary>
    private static void Upgrade(JournalDatabase database, int fromVersion)
    {
        database.Begin();
        try
        {
            JournalSchema.Migrate(database.Connection, database.Transaction, fromVersion);
            database.StampSchemaVersion();
            database.Commit();
        }
        catch
        {
            database.Rollback();
            throw;
        }
    }
}
