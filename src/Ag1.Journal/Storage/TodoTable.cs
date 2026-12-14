using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>todo_items</c> projection.</summary>
internal sealed class TodoTable : IDisposable
{
    private const string Columns = "item_id, session_id, text, status, position, created_seq, updated_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _countOpen;
    private readonly SqliteCommand _countInProgress;
    private readonly SqliteCommand _listSession;
    private readonly SqliteCommand _listAll;

    public TodoTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM todo_items WHERE item_id = $id;", database.Connection).Declare("$id");
        _upsert = new SqliteCommand(
            "INSERT INTO todo_items (" + Columns + ") VALUES ($id, $session, $text, $status, $position, $created, $updated) "
            + "ON CONFLICT (item_id) DO UPDATE SET text = excluded.text, status = excluded.status, position = excluded.position, updated_seq = excluded.updated_seq;",
            database.Connection).Declare("$id", "$session", "$text", "$status", "$position", "$created", "$updated");
        _countOpen = new SqliteCommand(
            "SELECT count(*) FROM todo_items WHERE session_id = $session AND status IN ('Open', 'InProgress');", database.Connection).Declare("$session");
        _countInProgress = new SqliteCommand(
            "SELECT count(*) FROM todo_items WHERE session_id = $session AND status = 'InProgress' AND item_id <> $id;", database.Connection).Declare("$session", "$id");
        _listSession = new SqliteCommand("SELECT " + Columns + " FROM todo_items WHERE session_id = $session ORDER BY position, created_seq;", database.Connection).Declare("$session");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM todo_items ORDER BY item_id;", database.Connection);
    }

    public TodoItemRow? Find(TodoItemId itemId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", itemId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>Inserts a new item, or writes every changeable column of an existing one.</summary>
    public void Write(TodoItemRow row) =>
        _database.Use(_upsert)
            .Bind("$id", row.ItemId)
            .Bind("$session", row.SessionId)
            .Bind("$text", row.Text)
            .Bind("$status", row.Status.ToString())
            .Bind("$position", row.Position)
            .Bind("$created", row.CreatedSeq.Value)
            .Bind("$updated", row.UpdatedSeq.Value)
            .ExecuteNonQuery();

    /// <summary>How many of the session's items are not done or cancelled.</summary>
    public int CountOpen(SessionId sessionId) => (int)(long)_database.Use(_countOpen).Bind("$session", sessionId).ExecuteScalar()!;

    /// <summary>How many of the session's items other than <paramref name="except"/> are in progress.</summary>
    public int CountInProgress(SessionId sessionId, TodoItemId except) =>
        (int)(long)_database.Use(_countInProgress).Bind("$session", sessionId).Bind("$id", except).ExecuteScalar()!;

    public List<TodoItemRow> ListSession(SessionId sessionId) => Read(_database.Use(_listSession).Bind("$session", sessionId));

    public List<TodoItemRow> ListAll() => Read(_database.Use(_listAll));

    public void Dispose()
    {
        _find.Dispose();
        _upsert.Dispose();
        _countOpen.Dispose();
        _countInProgress.Dispose();
        _listSession.Dispose();
        _listAll.Dispose();
    }

    private static List<TodoItemRow> Read(SqliteCommand command)
    {
        var rows = new List<TodoItemRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static TodoItemRow Map(SqliteDataReader reader) => new(
        reader.GetId<TodoItemId>(0),
        reader.GetId<SessionId>(1),
        reader.GetString(2),
        reader.GetEnum<TodoStatus>(3),
        reader.GetInt32(4),
        reader.GetSeq(5),
        reader.GetSeq(6));
}
