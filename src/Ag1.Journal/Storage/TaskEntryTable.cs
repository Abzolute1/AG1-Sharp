using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>task_entries</c> projection.</summary>
internal sealed class TaskEntryTable : IDisposable
{
    private const string Columns = "entry_id, session_id, kind, statement, confidence, reason, sources, status, superseded_by, created_seq, updated_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _countActive;
    private readonly SqliteCommand _oldestResolved;
    private readonly SqliteCommand _listSession;
    private readonly SqliteCommand _listAll;

    public TaskEntryTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM task_entries WHERE entry_id = $id;", database.Connection).Declare("$id");
        _upsert = new SqliteCommand(
            "INSERT INTO task_entries (" + Columns + ") VALUES ($id, $session, $kind, $statement, $confidence, $reason, $sources, $status, $by, $created, $updated) "
            + "ON CONFLICT (entry_id) DO UPDATE SET statement = excluded.statement, confidence = excluded.confidence, reason = excluded.reason, "
            + "sources = excluded.sources, status = excluded.status, superseded_by = excluded.superseded_by, updated_seq = excluded.updated_seq;",
            database.Connection).Declare("$id", "$session", "$kind", "$statement", "$confidence", "$reason", "$sources", "$status", "$by", "$created", "$updated");
        _countActive = new SqliteCommand("SELECT count(*) FROM task_entries WHERE session_id = $session AND status = 'Active';", database.Connection).Declare("$session");
        _oldestResolved = new SqliteCommand(
            "SELECT entry_id FROM task_entries WHERE session_id = $session AND status = 'Resolved' ORDER BY updated_seq, entry_id LIMIT 3;",
            database.Connection).Declare("$session");
        _listSession = new SqliteCommand("SELECT " + Columns + " FROM task_entries WHERE session_id = $session ORDER BY created_seq;", database.Connection).Declare("$session");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM task_entries ORDER BY entry_id;", database.Connection);
    }

    public TaskEntryRow? Find(TaskEntryId entryId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", entryId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>Inserts a new entry, or writes every changeable column of an existing one.</summary>
    public void Write(TaskEntryRow row) =>
        _database.Use(_upsert)
            .Bind("$id", row.EntryId)
            .Bind("$session", row.SessionId)
            .Bind("$kind", row.Kind.ToString())
            .Bind("$statement", row.Statement)
            .Bind("$confidence", row.Confidence?.ToString())
            .Bind("$reason", row.Reason)
            .Bind("$sources", row.Sources)
            .Bind("$status", row.Status.ToString())
            .Bind("$by", row.SupersededBy is { } by ? TypedId.Format(by) : null)
            .Bind("$created", row.CreatedSeq.Value)
            .Bind("$updated", row.UpdatedSeq.Value)
            .ExecuteNonQuery();

    public int CountActive(SessionId sessionId) => (int)(long)_database.Use(_countActive).Bind("$session", sessionId).ExecuteScalar()!;

    /// <summary>The session's oldest resolved entries, at most three, the ones a capacity refusal suggests superseding.</summary>
    public List<string> OldestResolved(SessionId sessionId)
    {
        var ids = new List<string>();
        using SqliteDataReader reader = _database.Use(_oldestResolved).Bind("$session", sessionId).ExecuteReader();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    public List<TaskEntryRow> ListSession(SessionId sessionId) => Read(_database.Use(_listSession).Bind("$session", sessionId));

    public List<TaskEntryRow> ListAll() => Read(_database.Use(_listAll));

    public void Dispose()
    {
        _find.Dispose();
        _upsert.Dispose();
        _countActive.Dispose();
        _oldestResolved.Dispose();
        _listSession.Dispose();
        _listAll.Dispose();
    }

    private static List<TaskEntryRow> Read(SqliteCommand command)
    {
        var rows = new List<TaskEntryRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static TaskEntryRow Map(SqliteDataReader reader) => new(
        reader.GetId<TaskEntryId>(0),
        reader.GetId<SessionId>(1),
        reader.GetEnum<TaskEntryKind>(2),
        reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetEnum<Confidence>(4),
        reader.GetNullableString(5),
        reader.GetString(6),
        reader.GetEnum<TaskEntryStatus>(7),
        reader.IsDBNull(8) ? null : reader.GetId<TaskEntryId>(8),
        reader.GetSeq(9),
        reader.GetSeq(10));
}
