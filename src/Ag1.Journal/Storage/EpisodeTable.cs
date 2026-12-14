using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>episodes</c> projection.</summary>
internal sealed class EpisodeTable : IDisposable
{
    private const string Columns = "episode_id, session_id, title, state, outcome, claims, claim_count, first_seq, last_seq, opened_seq, closed_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _findOpen;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _listSession;
    private readonly SqliteCommand _listAll;
    private readonly SqliteCommand _listClosedInWorkspace;

    public EpisodeTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM episodes WHERE episode_id = $id;", database.Connection).Declare("$id");
        _findOpen = new SqliteCommand("SELECT " + Columns + " FROM episodes WHERE session_id = $session AND state = 'Open';", database.Connection).Declare("$session");
        _upsert = new SqliteCommand(
            "INSERT INTO episodes (" + Columns + ") VALUES ($id, $session, $title, $state, $outcome, $claims, $count, $first, $last, $opened, $closed) "
            + "ON CONFLICT (episode_id) DO UPDATE SET state = excluded.state, outcome = excluded.outcome, claims = excluded.claims, "
            + "claim_count = excluded.claim_count, first_seq = excluded.first_seq, last_seq = excluded.last_seq, closed_seq = excluded.closed_seq;",
            database.Connection).Declare("$id", "$session", "$title", "$state", "$outcome", "$claims", "$count", "$first", "$last", "$opened", "$closed");
        _listSession = new SqliteCommand("SELECT " + Columns + " FROM episodes WHERE session_id = $session ORDER BY opened_seq;", database.Connection).Declare("$session");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM episodes ORDER BY episode_id;", database.Connection);
        _listClosedInWorkspace = new SqliteCommand(
            "SELECT " + Columns + " FROM episodes WHERE state = 'Closed' AND session_id IN (SELECT session_id FROM sessions WHERE workspace_id = $workspace) ORDER BY closed_seq;",
            database.Connection).Declare("$workspace");
    }

    public EpisodeRow? Find(EpisodeId episodeId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", episodeId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>The session's open episode; a session has one at most.</summary>
    public EpisodeRow? FindOpen(SessionId sessionId)
    {
        using SqliteDataReader reader = _database.Use(_findOpen).Bind("$session", sessionId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>Inserts a new episode, or writes how an open one closed.</summary>
    public void Write(EpisodeRow row) =>
        _database.Use(_upsert)
            .Bind("$id", row.EpisodeId)
            .Bind("$session", row.SessionId)
            .Bind("$title", row.Title)
            .Bind("$state", row.Open ? "Open" : "Closed")
            .Bind("$outcome", row.Outcome?.ToString())
            .Bind("$claims", row.Claims)
            .Bind("$count", row.ClaimCount)
            .Bind("$first", row.FirstSeq)
            .Bind("$last", row.LastSeq)
            .Bind("$opened", row.OpenedSeq.Value)
            .Bind("$closed", row.ClosedSeq?.Value)
            .ExecuteNonQuery();

    public List<EpisodeRow> ListSession(SessionId sessionId) => Read(_database.Use(_listSession).Bind("$session", sessionId));

    public List<EpisodeRow> ListAll() => Read(_database.Use(_listAll));

    /// <summary>The closed episodes of every session of <paramref name="workspace"/>, oldest closed first.</summary>
    public List<EpisodeRow> ListClosedInWorkspace(WorkspaceId workspace) => Read(_database.Use(_listClosedInWorkspace).Bind("$workspace", workspace));

    public void Dispose()
    {
        _find.Dispose();
        _findOpen.Dispose();
        _upsert.Dispose();
        _listSession.Dispose();
        _listClosedInWorkspace.Dispose();
        _listAll.Dispose();
    }

    private static List<EpisodeRow> Read(SqliteCommand command)
    {
        var rows = new List<EpisodeRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static EpisodeRow Map(SqliteDataReader reader) => new(
        reader.GetId<EpisodeId>(0),
        reader.GetId<SessionId>(1),
        reader.GetString(2),
        string.Equals(reader.GetString(3), "Open", StringComparison.Ordinal),
        reader.IsDBNull(4) ? null : reader.GetEnum<EpisodeOutcome>(4),
        reader.GetNullableString(5),
        reader.GetInt32(6),
        reader.IsDBNull(7) ? null : reader.GetInt64(7),
        reader.IsDBNull(8) ? null : reader.GetInt64(8),
        reader.GetSeq(9),
        reader.GetNullableSeq(10));
}
