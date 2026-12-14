using System.Globalization;
using Ag1.Domain.Errors;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>
/// The copy of the database a writer takes before it upgrades the journal's schema (audit J9). It goes to
/// <see cref="JournalPaths.Backups"/> as <c>journal-&lt;UTC time&gt;-v&lt;old version&gt;.db</c>, a complete SQLite
/// database written by <c>VACUUM INTO</c>, which an older build can open again once it is copied over <c>journal.db</c>
/// (blobs are not copied: they are content-addressed and never change). The newest <see cref="Kept"/> copies are kept;
/// older copies of this name are removed after a new one is complete, and nothing else in the folder is touched. When
/// the copy cannot be made, nothing is upgraded and the open fails.
/// </summary>
internal static class JournalBackups
{
    /// <summary>How many pre-upgrade copies are kept.</summary>
    public const int Kept = 3;

    private const string Pattern = "journal-*-v*.db";

    /// <summary>Copies the database before an upgrade from <paramref name="fromVersion"/>, then removes the copies beyond <see cref="Kept"/>.</summary>
    /// <returns>The path of the new copy.</returns>
    /// <exception cref="JournalException"><see cref="ErrorCodes.JournalStorageFailure"/>: the copy could not be made; nothing changed.</exception>
    public static string TakeBeforeUpgrade(JournalDatabase database, JournalPaths paths, int fromVersion, DateTimeOffset now)
    {
        string path = Path.Combine(
            paths.Backups,
            string.Create(CultureInfo.InvariantCulture, $"journal-{now.UtcDateTime:yyyyMMdd'T'HHmmssfffffff'Z'}-v{fromVersion}.db"));
        try
        {
            Directory.CreateDirectory(paths.Backups);
            database.CopyInto(path);
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
        {
            DeletePartial(path);
            throw new JournalException(
                ErrorCodes.JournalStorageFailure,
                $"The journal could not be copied to '{path}' before its schema is upgraded from version {fromVersion} to {JournalSchema.Version}, so it was not upgraded ({Describe(error)}). Free some disk space and start again.",
                error);
        }

        Prune(paths.Backups);
        return path;
    }

    /// <summary>The pre-upgrade copies in <paramref name="folder"/>, oldest first (the names sort by time).</summary>
    public static string[] List(string folder) =>
        Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, Pattern).Order(StringComparer.Ordinal)] : [];

    private static void Prune(string folder)
    {
        string[] copies = List(folder);
        foreach (string old in copies.Take(Math.Max(0, copies.Length - Kept)))
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A copy that cannot be removed now is removed after a later upgrade; keeping one too many is harmless.
            }
        }
    }

    private static void DeletePartial(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An unfinished copy left behind is never taken for a complete one: the next copy has another name.
        }
    }

    private static string Describe(Exception error) => error is SqliteException sqlite ? SqliteFailure.Codes(sqlite) : error.Message;
}
