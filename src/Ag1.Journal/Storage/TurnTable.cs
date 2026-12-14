using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>turns</c> projection.</summary>
internal sealed class TurnTable : IDisposable
{
    private const string Columns = "turn_id, session_id, state, outcome, requests, pending_request, pending_digest, pending_sent, started_seq, ended_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _findOpen;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _update;
    private readonly SqliteCommand _listAll;
    private readonly SqliteCommand _listOpen;

    public TurnTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM turns WHERE turn_id = $id;", database.Connection).Declare("$id");
        _findOpen = new SqliteCommand("SELECT " + Columns + " FROM turns WHERE session_id = $session AND state = 'Open';", database.Connection).Declare("$session");
        _insert = new SqliteCommand(
            "INSERT INTO turns (" + Columns + ") VALUES ($id, $session, $state, $outcome, $requests, $pending, $digest, $sent, $started, $ended);",
            database.Connection).Declare("$id", "$session", "$state", "$outcome", "$requests", "$pending", "$digest", "$sent", "$started", "$ended");
        _update = new SqliteCommand(
            "UPDATE turns SET state = $state, outcome = $outcome, requests = $requests, pending_request = $pending, pending_digest = $digest, pending_sent = $sent, ended_seq = $ended WHERE turn_id = $id;",
            database.Connection).Declare("$id", "$state", "$outcome", "$requests", "$pending", "$digest", "$sent", "$ended");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM turns ORDER BY turn_id;", database.Connection);
        _listOpen = new SqliteCommand("SELECT " + Columns + " FROM turns WHERE state = 'Open' ORDER BY turn_id;", database.Connection);
    }

    public TurnRow? Find(TurnId id)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", id).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>The open turn of a session; a session has at most one.</summary>
    public TurnRow? FindOpen(SessionId session)
    {
        using SqliteDataReader reader = _database.Use(_findOpen).Bind("$session", session).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Insert(TurnRow row) =>
        _database.Use(_insert)
            .Bind("$id", row.TurnId)
            .Bind("$session", row.SessionId)
            .Bind("$state", row.State.ToString())
            .Bind("$outcome", row.Outcome?.ToString())
            .Bind("$requests", row.Requests)
            .Bind("$pending", row.PendingRequest)
            .Bind("$digest", row.PendingDigest)
            .Bind("$sent", row.PendingSent ? 1 : 0)
            .Bind("$started", row.StartedSeq.Value)
            .Bind("$ended", row.EndedSeq?.Value)
            .ExecuteNonQuery();

    public void Update(TurnRow row) =>
        _database.Use(_update)
            .Bind("$id", row.TurnId)
            .Bind("$state", row.State.ToString())
            .Bind("$outcome", row.Outcome?.ToString())
            .Bind("$requests", row.Requests)
            .Bind("$pending", row.PendingRequest)
            .Bind("$digest", row.PendingDigest)
            .Bind("$sent", row.PendingSent ? 1 : 0)
            .Bind("$ended", row.EndedSeq?.Value)
            .ExecuteNonQuery();

    public List<TurnRow> ListAll() => ReadAll(_listAll);

    public List<TurnRow> ListOpen() => ReadAll(_listOpen);

    public void Dispose()
    {
        _find.Dispose();
        _findOpen.Dispose();
        _insert.Dispose();
        _update.Dispose();
        _listAll.Dispose();
        _listOpen.Dispose();
    }

    private List<TurnRow> ReadAll(SqliteCommand command)
    {
        var rows = new List<TurnRow>();
        using SqliteDataReader reader = _database.Use(command).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static TurnRow Map(SqliteDataReader reader) => new(
        reader.GetId<TurnId>(0),
        reader.GetId<SessionId>(1),
        reader.GetEnum<TurnState>(2),
        reader.IsDBNull(3) ? null : reader.GetEnum<TurnOutcome>(3),
        reader.GetInt32(4),
        reader.IsDBNull(5) ? null : reader.GetInt32(5),
        reader.GetNullableDigest(6),
        reader.GetInt32(7) != 0,
        reader.GetSeq(8),
        reader.GetNullableSeq(9));
}
