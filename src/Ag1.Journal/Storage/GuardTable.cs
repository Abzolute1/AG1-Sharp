using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>guard_observations</c> projection.</summary>
internal sealed class GuardTable : IDisposable
{
    private const string Columns = "session_id, observation_seq, tool, args_digest, target_revision, result_digest, observed_utc, blocked, cleared_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _recent;
    private readonly SqliteCommand _clear;
    private readonly SqliteCommand _listSession;
    private readonly SqliteCommand _listAll;

    public GuardTable(JournalDatabase database)
    {
        _database = database;
        _insert = new SqliteCommand(
            "INSERT INTO guard_observations (" + Columns + ") VALUES ($session, $seq, $tool, $args, $target, $result, $observed, $blocked, NULL);",
            database.Connection).Declare("$session", "$seq", "$tool", "$args", "$target", "$result", "$observed", "$blocked");
        _recent = new SqliteCommand(
            "SELECT " + Columns + " FROM guard_observations WHERE session_id = $session AND blocked = 0 AND cleared_seq IS NULL ORDER BY observation_seq DESC LIMIT 64;",
            database.Connection).Declare("$session");
        _clear = new SqliteCommand(
            "UPDATE guard_observations SET cleared_seq = $seq WHERE session_id = $session AND target_revision = $target AND cleared_seq IS NULL;",
            database.Connection).Declare("$session", "$target", "$seq");
        _listSession = new SqliteCommand("SELECT " + Columns + " FROM guard_observations WHERE session_id = $session ORDER BY observation_seq;", database.Connection).Declare("$session");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM guard_observations ORDER BY session_id, observation_seq;", database.Connection);
    }

    public void Insert(GuardObservationRow row) =>
        _database.Use(_insert)
            .Bind("$session", row.SessionId)
            .Bind("$seq", row.ObservationSeq)
            .Bind("$tool", row.Tool)
            .Bind("$args", row.ArgsDigest)
            .Bind("$target", row.TargetRevision)
            .Bind("$result", row.ResultDigest)
            .Bind("$observed", row.ObservedUtc)
            .Bind("$blocked", row.Blocked ? 1 : 0)
            .ExecuteNonQuery();

    /// <summary>The guard's records of the session: its last 64 observations of calls that ran and were not cleared, newest first.</summary>
    public List<GuardObservationRow> Recent(SessionId sessionId) => Read(_database.Use(_recent).Bind("$session", sessionId));

    /// <summary>Clears what the guard saw of <paramref name="target"/> in the session; returns how many records it cleared.</summary>
    public int Clear(SessionId sessionId, Sha256Digest target, long seq) =>
        _database.Use(_clear).Bind("$session", sessionId).Bind("$target", target).Bind("$seq", seq).ExecuteNonQuery();

    public List<GuardObservationRow> ListSession(SessionId sessionId) => Read(_database.Use(_listSession).Bind("$session", sessionId));

    public List<GuardObservationRow> ListAll() => Read(_database.Use(_listAll));

    public void Dispose()
    {
        _insert.Dispose();
        _recent.Dispose();
        _clear.Dispose();
        _listSession.Dispose();
        _listAll.Dispose();
    }

    private static List<GuardObservationRow> Read(SqliteCommand command)
    {
        var rows = new List<GuardObservationRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new GuardObservationRow(
                reader.GetId<SessionId>(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetDigest(3),
                reader.GetNullableDigest(4),
                reader.GetNullableDigest(5),
                reader.GetInstant(6),
                reader.GetInt32(7) != 0,
                reader.GetNullableSeq(8)));
        }

        return rows;
    }
}
