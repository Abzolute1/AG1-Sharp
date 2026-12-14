using Ag1.Testing.Journals;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Support;

/// <summary>The SQL that takes a journal back from schema version 18 (owner memory of 2026-12-12), kept apart from <see cref="Tamper"/> for length.</summary>
internal static class SchemaEighteenSql
{
    /// <summary>Makes the file exactly what a schema version 17 build wrote: version 18 changed no table, so only the stamp goes back.</summary>
    public static void DowngradeToVersionSeventeen(TempJournal journal)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = journal.Paths.Database, Pooling = false }.ToString());
        connection.Open();
        using var command = new SqliteCommand("PRAGMA user_version = 17; UPDATE meta SET value = '17' WHERE key = 'schema_version';", connection);
        command.ExecuteNonQuery();
    }
}
