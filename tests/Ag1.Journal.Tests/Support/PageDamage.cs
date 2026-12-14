using System.Globalization;
using Ag1.Testing.Journals;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Support;

/// <summary>
/// Damages a closed journal's file below SQLite, the way a disk fault would: the page that holds a table's root gets a
/// header no b-tree page has. <c>PRAGMA quick_check</c> reports it; nothing notices until that table is read.
/// </summary>
internal static class PageDamage
{
    /// <summary>Breaks the root page of <paramref name="table"/>, which must be a table the writer's open never reads.</summary>
    public static void BreakRootPage(TempJournal journal, string table)
    {
        journal.MarkDamaged();
        long root;
        long pageSize;
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = journal.Paths.Database, Pooling = false }.ToString()))
        {
            connection.Open();
            using var rootOf = new SqliteCommand("SELECT rootpage FROM sqlite_master WHERE type = 'table' AND name = $name;", connection);
            rootOf.Parameters.AddWithValue("$name", table);
            root = Convert.ToInt64(rootOf.ExecuteScalar(), CultureInfo.InvariantCulture);
            using var size = new SqliteCommand("PRAGMA page_size;", connection);
            pageSize = Convert.ToInt64(size.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        Assert.True(root > 1, $"table {table} has no root page of its own");
        using var file = new FileStream(journal.Paths.Database, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        file.Position = (root - 1) * pageSize;
        file.Write([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);
    }

    /// <summary>Leaves the record a crash leaves for <paramref name="epoch"/>: its row still <c>Open</c>, as if no <c>journal.epoch_closed</c> had committed.</summary>
    public static void LeaveEpochOpen(TempJournal journal, int epoch)
    {
        journal.MarkDamaged();
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = journal.Paths.Database, Pooling = false }.ToString());
        connection.Open();
        using var command = new SqliteCommand("UPDATE epochs SET state = 'Open', closed_utc = NULL, last_seq = NULL WHERE epoch = $epoch;", connection);
        command.Parameters.AddWithValue("$epoch", epoch);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    /// <summary>Removes a <c>meta</c> key, as a journal written before the key existed lacks it.</summary>
    public static void RemoveMeta(TempJournal journal, string key)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = journal.Paths.Database, Pooling = false }.ToString());
        connection.Open();
        using var command = new SqliteCommand("DELETE FROM meta WHERE key = $key;", connection);
        command.Parameters.AddWithValue("$key", key);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    /// <summary>The value of a <c>meta</c> key of a closed journal, or null.</summary>
    public static string? Meta(TempJournal journal, string key)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = journal.Paths.Database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using var command = new SqliteCommand("SELECT value FROM meta WHERE key = $key;", connection);
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }
}
