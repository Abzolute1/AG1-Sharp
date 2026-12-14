using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes a session's focus, the six <c>focus_*</c> columns of <c>sessions</c> (schema 6).</summary>
internal sealed class FocusTable : IDisposable
{
    private const string Columns = "session_id, focus_objective, focus_phase, focus_subgoal, focus_next_action, focus_blocker_id, focus_checkpoint_id";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _set;
    private readonly SqliteCommand _listAll;

    public FocusTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM sessions WHERE session_id = $session;", database.Connection).Declare("$session");
        _set = new SqliteCommand(
            "UPDATE sessions SET focus_objective = $objective, focus_phase = $phase, focus_subgoal = $subgoal, focus_next_action = $next, "
            + "focus_blocker_id = $blocker, focus_checkpoint_id = $checkpoint WHERE session_id = $session;",
            database.Connection).Declare("$session", "$objective", "$phase", "$subgoal", "$next", "$blocker", "$checkpoint");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM sessions ORDER BY session_id;", database.Connection);
    }

    public FocusRow? Find(SessionId sessionId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$session", sessionId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Set(FocusRow row) =>
        _database.Use(_set)
            .Bind("$session", row.SessionId)
            .Bind("$objective", row.Objective)
            .Bind("$phase", row.Phase)
            .Bind("$subgoal", row.Subgoal)
            .Bind("$next", row.NextAction)
            .Bind("$blocker", row.BlockerId is { } blocker ? TypedId.Format(blocker) : null)
            .Bind("$checkpoint", row.CheckpointId is { } checkpoint ? TypedId.Format(checkpoint) : null)
            .ExecuteNonQuery();

    /// <summary>The focus of every session, empty ones included, in session order.</summary>
    public List<FocusRow> ListAll()
    {
        var rows = new List<FocusRow>();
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
        _set.Dispose();
        _listAll.Dispose();
    }

    private static FocusRow Map(SqliteDataReader reader) => new(
        reader.GetId<SessionId>(0),
        reader.GetNullableString(1),
        reader.GetNullableString(2),
        reader.GetNullableString(3),
        reader.GetNullableString(4),
        reader.IsDBNull(5) ? null : reader.GetId<TaskEntryId>(5),
        reader.IsDBNull(6) ? null : reader.GetId<TaskEntryId>(6));
}
