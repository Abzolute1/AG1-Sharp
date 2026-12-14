using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Support;

/// <summary>The SQL that takes a journal back from schema version 16 (2026-12-10), kept apart from <see cref="Tamper"/> for length.</summary>
internal static class SchemaSixteenSql
{
    /// <summary>Drops what version 16 added: the plan rules and the plan revisions.</summary>
    public static void Drop(SqliteConnection connection)
    {
        using var command = new SqliteCommand("DROP TABLE plan_revisions; DROP TABLE goal_plan_rules;", connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Makes the file exactly what a schema version 15 build wrote: no plan rules or revisions, version 15.</summary>
    public static void DowngradeToVersionFifteen(SqliteConnection connection)
    {
        Drop(connection);
        using var command = new SqliteCommand("PRAGMA user_version = 15; UPDATE meta SET value = '15' WHERE key = 'schema_version';", connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Makes the file exactly what a schema version 14 build wrote: no plan tables, receipts of a build or a test only, version 14.</summary>
    public static void DowngradeToVersionFourteen(SqliteConnection connection)
    {
        Drop(connection);
        SchemaFifteenSql.DropStrength(connection);
        using var command = new SqliteCommand("PRAGMA user_version = 14; UPDATE meta SET value = '14' WHERE key = 'schema_version';", connection);
        command.ExecuteNonQuery();
    }
}
