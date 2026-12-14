using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Journal.Storage;
using Ag1.Journal.Verification;
using Ag1.Journal.Writing;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal;

/// <summary>
/// The entry points to a journal directory: one writer (which recovers on open), any number of readers, full
/// verification, and salvage of a damaged journal.
/// </summary>
public static class SqliteJournal
{
    /// <summary>
    /// Opens the journal for writing, creating it if absent. Opening takes the single-writer lock, checks the file
    /// (when its last writer did not end cleanly, or before an upgrade, which is preceded by a copy of the file) and the
    /// recent hash chain, and runs the recovery transaction: a new epoch, and every unfinished operation, approval,
    /// ticket and active session of earlier epochs made terminal (design spec §7.4; audit J2, J9).
    /// </summary>
    /// <exception cref="JournalException">
    /// <see cref="ErrorCodes.JournalLocked"/> when another writer holds the journal; an integrity code when the
    /// file or chain is damaged; <see cref="ErrorCodes.JournalStorageFailure"/> when recovery could not commit.
    /// </exception>
    public static Task<JournalWriter> OpenWriterAsync(
        string directory,
        JournalOptions options,
        TimeProvider time,
        IIdSource ids,
        CancellationToken cancellationToken) =>
        JournalWriter.OpenAsync(new JournalPaths(directory), options, time, ids, WriterSeams.Product, cancellationToken);

    /// <summary>
    /// Whether a journal that <see cref="OpenWriterAsync(string, JournalOptions, TimeProvider, IIdSource, CancellationToken)"/>
    /// refused with <paramref name="error"/> can still be served read-only (audit J1): it failed an integrity check
    /// (design spec §7.4 step 2, "failure → Integrity, read-only"), or its storage failed while it was opened. A journal
    /// another writer holds cannot.
    /// </summary>
    public static bool CanOpenReadOnly(JournalException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Class == ErrorClass.Integrity || error.Code == ErrorCodes.JournalStorageFailure;
    }

    /// <summary>
    /// Holds the journal as its writer and serves it read-only, after <see cref="OpenWriterAsync(string, JournalOptions, TimeProvider, IIdSource, CancellationToken)"/>
    /// refused it with <paramref name="reason"/> (audit J1). Its <see cref="JournalWriter.Reader"/> and blob reads answer as
    /// far as the file can be read; every write is refused with <see cref="JournalWriter.Fault"/>: for an integrity failure
    /// <see cref="ErrorCodes.JournalReadOnly"/>, whose message names the failure and the repair; for a storage failure the
    /// failure itself, which <see cref="JournalWriter.ReopenAsync"/> may overcome later.
    /// </summary>
    /// <exception cref="JournalException"><see cref="ErrorCodes.JournalLocked"/> when another writer holds the journal.</exception>
    public static Task<JournalWriter> OpenReadOnlyAsync(
        string directory,
        JournalOptions options,
        TimeProvider time,
        IIdSource ids,
        JournalException reason,
        CancellationToken cancellationToken) =>
        JournalWriter.OpenReadOnlyAsync(new JournalPaths(directory), options, time, ids, WriterSeams.Product, reason, cancellationToken);

    /// <summary>
    /// Opens a read-only view of an existing journal on a connection of its own, for a process that holds no writer
    /// of it (design spec P1.4 item 8, revision 11). The process that holds the writer reads through
    /// <see cref="JournalWriter.Reader"/>, on the journal task.
    /// </summary>
    /// <exception cref="JournalException"><see cref="ErrorCodes.JournalUnreadable"/> when there is no readable journal.</exception>
    public static JournalReader OpenReader(string directory)
    {
        var paths = new JournalPaths(directory);
        JournalDatabase database = JournalDatabase.OpenForRead(paths);
        try
        {
            return new JournalReader(new JournalTables(database));
        }
        catch (SqliteException error)
        {
            database.Dispose();
            throw new JournalException(ErrorCodes.JournalUnreadable, $"The journal at '{paths.Directory}' could not be read ({SqliteFailure.Codes(error)}).", error);
        }
    }

    /// <summary>Verifies the whole journal without modifying it. A damaged journal is reported in the result.</summary>
    /// <exception cref="JournalException"><see cref="ErrorCodes.JournalUnreadable"/> when the journal is missing, locked or unreadable.</exception>
    public static JournalVerification Verify(string directory, CancellationToken cancellationToken) =>
        JournalVerifier.Verify(new JournalPaths(directory), cancellationToken);

    /// <summary>
    /// Rebuilds a journal that fails verification (audit J1), holding its writer lock: the events up to the first that
    /// fails are kept exactly as stored, the projections are rebuilt from them by the writer's own rules, the blob index and
    /// the vault's values are kept where their content still checks, and the new file is verified before the damaged one is
    /// moved to the <c>backups</c> folder and the new one takes its place. A journal that verifies is left as it is.
    /// </summary>
    /// <exception cref="JournalException">
    /// <see cref="ErrorCodes.JournalLocked"/> while a Host holds the journal; <see cref="ErrorCodes.JournalUnreadable"/>,
    /// <see cref="ErrorCodes.NotAJournal"/> or <see cref="ErrorCodes.JournalSchemaTooNew"/> when nothing can be salvaged. In
    /// every failure nothing was changed.
    /// </exception>
    public static JournalSalvage Salvage(string directory, TimeProvider time, IIdSource ids, CancellationToken cancellationToken) =>
        JournalSalvager.Salvage(new JournalPaths(directory), time, ids, cancellationToken);

    /// <summary>
    /// Opens a writer with the journal's seams given (AC-1.24, revision 11; audit J4): how it holds the journal, what is
    /// told before recovery commits, and what is told before each projection rule runs. The product uses the public
    /// overload; tests reach this one.
    /// </summary>
    internal static Task<JournalWriter> OpenWriterAsync(
        string directory,
        JournalOptions options,
        TimeProvider time,
        IIdSource ids,
        WriterSeams seams,
        CancellationToken cancellationToken) =>
        JournalWriter.OpenAsync(new JournalPaths(directory), options, time, ids, seams, cancellationToken);
}
