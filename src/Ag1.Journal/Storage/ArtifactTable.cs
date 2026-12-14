using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>artifacts</c> projection.</summary>
internal sealed class ArtifactTable : IDisposable
{
    private const string Columns = "artifact_id, session_id, kind, sha256, bytes, tool, op_id, turn_id, selector, message_seq, file_reference, lines, recorded_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _findResult;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _listAll;

    public ArtifactTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM artifacts WHERE artifact_id = $id;", database.Connection).Declare("$id");
        _findResult = new SqliteCommand("SELECT " + Columns + " FROM artifacts WHERE op_id = $operation AND kind = 'Result';", database.Connection).Declare("$operation");
        _insert = new SqliteCommand(
            "INSERT INTO artifacts (" + Columns + ") VALUES ($id, $session, $kind, $sha256, $bytes, $tool, $operation, $turn, $selector, $message, $file, $lines, $recorded);",
            database.Connection).Declare("$id", "$session", "$kind", "$sha256", "$bytes", "$tool", "$operation", "$turn", "$selector", "$message", "$file", "$lines", "$recorded");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM artifacts ORDER BY artifact_id;", database.Connection);
    }

    public ArtifactRow? Find(ArtifactId id)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", id).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>The artifact of an operation's result; an operation has at most one.</summary>
    public ArtifactRow? FindResult(OperationId operation)
    {
        using SqliteDataReader reader = _database.Use(_findResult).Bind("$operation", operation).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Insert(ArtifactRow row) =>
        _database.Use(_insert)
            .Bind("$id", row.ArtifactId)
            .Bind("$session", row.SessionId)
            .Bind("$kind", row.Kind.ToString())
            .Bind("$sha256", row.Sha256)
            .Bind("$bytes", row.Bytes)
            .Bind("$tool", row.Tool)
            .Bind("$operation", row.OperationId is { } operation ? TypedId.Format(operation) : null)
            .Bind("$turn", row.TurnId is { } turn ? TypedId.Format(turn) : null)
            .Bind("$selector", row.Selector)
            .Bind("$message", row.MessageSeq)
            .Bind("$file", row.FileReference)
            .Bind("$lines", row.Lines)
            .Bind("$recorded", row.RecordedSeq.Value)
            .ExecuteNonQuery();

    public List<ArtifactRow> ListAll()
    {
        var rows = new List<ArtifactRow>();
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
        _findResult.Dispose();
        _insert.Dispose();
        _listAll.Dispose();
    }

    private static ArtifactRow Map(SqliteDataReader reader) => new(
        reader.GetId<ArtifactId>(0),
        reader.GetId<SessionId>(1),
        reader.GetEnum<ArtifactKind>(2),
        reader.GetDigest(3),
        reader.GetInt64(4),
        reader.GetString(5),
        reader.IsDBNull(6) ? null : reader.GetId<OperationId>(6),
        reader.IsDBNull(7) ? null : reader.GetId<TurnId>(7),
        reader.GetNullableString(8),
        reader.IsDBNull(9) ? null : reader.GetInt64(9),
        reader.GetNullableString(10),
        reader.GetNullableString(11),
        reader.GetSeq(12));
}
