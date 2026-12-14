using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>leases</c> projection.</summary>
internal sealed class LeaseTable : IDisposable
{
    private const string Columns = "session_id, artifact_id, minutes, state, released_by, granted_seq, expires_utc, closed_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _countActive;
    private readonly SqliteCommand _countExpired;
    private readonly SqliteCommand _listSession;
    private readonly SqliteCommand _listAll;

    public LeaseTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM leases WHERE session_id = $session AND artifact_id = $artifact;", database.Connection).Declare("$session", "$artifact");
        _upsert = new SqliteCommand(
            "INSERT INTO leases (" + Columns + ") VALUES ($session, $artifact, $minutes, $state, $by, $granted, $expires, $closed) "
            + "ON CONFLICT (session_id, artifact_id) DO UPDATE SET minutes = excluded.minutes, state = excluded.state, released_by = excluded.released_by, "
            + "granted_seq = excluded.granted_seq, expires_utc = excluded.expires_utc, closed_seq = excluded.closed_seq;",
            database.Connection).Declare("$session", "$artifact", "$minutes", "$state", "$by", "$granted", "$expires", "$closed");
        _countActive = new SqliteCommand("SELECT count(*) FROM leases WHERE session_id = $session AND state = 'Active';", database.Connection).Declare("$session");
        _countExpired = new SqliteCommand(
            "SELECT count(*) FROM leases WHERE session_id = $session AND state = 'Active' AND expires_utc <= $now;", database.Connection).Declare("$session", "$now");
        _listSession = new SqliteCommand("SELECT " + Columns + " FROM leases WHERE session_id = $session ORDER BY artifact_id;", database.Connection).Declare("$session");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM leases ORDER BY session_id, artifact_id;", database.Connection);
    }

    public LeaseRow? Find(SessionId sessionId, ArtifactId artifactId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$session", sessionId).Bind("$artifact", artifactId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>Inserts a lease, or writes every changeable column of an existing one.</summary>
    public void Write(LeaseRow row) =>
        _database.Use(_upsert)
            .Bind("$session", row.SessionId)
            .Bind("$artifact", row.ArtifactId)
            .Bind("$minutes", row.Minutes)
            .Bind("$state", StateOf(row))
            .Bind("$by", row.ReleasedBy is { } receipt ? TypedId.Format(receipt) : null)
            .Bind("$granted", row.GrantedSeq.Value)
            .Bind("$expires", row.ExpiresUtc)
            .Bind("$closed", row.ClosedSeq?.Value)
            .ExecuteNonQuery();

    public int CountActive(SessionId sessionId) => (int)(long)_database.Use(_countActive).Bind("$session", sessionId).ExecuteScalar()!;

    /// <summary>How many of the session's active leases have expired by <paramref name="now"/>.</summary>
    public int CountExpired(SessionId sessionId, DateTimeOffset now) =>
        (int)(long)_database.Use(_countExpired).Bind("$session", sessionId).Bind("$now", now).ExecuteScalar()!;

    public List<LeaseRow> ListSession(SessionId sessionId) => Read(_database.Use(_listSession).Bind("$session", sessionId));

    public List<LeaseRow> ListAll() => Read(_database.Use(_listAll));

    public void Dispose()
    {
        _find.Dispose();
        _upsert.Dispose();
        _countActive.Dispose();
        _countExpired.Dispose();
        _listSession.Dispose();
        _listAll.Dispose();
    }

    private static string StateOf(LeaseRow row) =>
        row.Active ? "Active" : row.Ended == LeaseRelease.Expired ? "Expired" : "Released";

    private static List<LeaseRow> Read(SqliteCommand command)
    {
        var rows = new List<LeaseRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static LeaseRow Map(SqliteDataReader reader)
    {
        string state = reader.GetString(3);
        VerificationId? receipt = reader.IsDBNull(4) ? null : reader.GetId<VerificationId>(4);
        LeaseRelease? ended = state switch
        {
            "Active" => null,
            "Expired" => LeaseRelease.Expired,
            _ => receipt is null ? LeaseRelease.Released : LeaseRelease.Receipt,
        };
        return new LeaseRow(
            reader.GetId<SessionId>(0),
            reader.GetId<ArtifactId>(1),
            reader.GetInt32(2),
            string.Equals(state, "Active", StringComparison.Ordinal),
            ended,
            receipt,
            reader.GetSeq(5),
            reader.GetInstant(6),
            reader.GetNullableSeq(7));
    }
}
