using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>memory_docs</c> projection.</summary>
internal sealed class MemoryTable : IDisposable
{
    private const string Columns = "scope_key, version, digest, active_entries, updated_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _listAll;

    public MemoryTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM memory_docs WHERE scope_key = $scope;", database.Connection).Declare("$scope");
        _upsert = new SqliteCommand(
            "INSERT INTO memory_docs (" + Columns + ") VALUES ($scope, $version, $digest, $active, $updated) "
            + "ON CONFLICT (scope_key) DO UPDATE SET version = excluded.version, digest = excluded.digest, active_entries = excluded.active_entries, updated_seq = excluded.updated_seq;",
            database.Connection).Declare("$scope", "$version", "$digest", "$active", "$updated");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM memory_docs ORDER BY scope_key;", database.Connection);
    }

    public MemoryDocRow? Find(string scopeKey)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$scope", scopeKey).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Write(MemoryDocRow row) =>
        _database.Use(_upsert)
            .Bind("$scope", row.ScopeKey)
            .Bind("$version", row.Version)
            .Bind("$digest", row.Digest)
            .Bind("$active", row.ActiveEntries)
            .Bind("$updated", row.UpdatedSeq.Value)
            .ExecuteNonQuery();

    public List<MemoryDocRow> ListAll()
    {
        var rows = new List<MemoryDocRow>();
        using SqliteDataReader reader = _database.Use(_listAll).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    public void Dispose()
    {
        _find.Dispose();
        _upsert.Dispose();
        _listAll.Dispose();
    }

    private static MemoryDocRow Map(SqliteDataReader reader) => new(reader.GetString(0), reader.GetInt32(1), reader.GetDigest(2), reader.GetInt32(3), reader.GetSeq(4));
}
