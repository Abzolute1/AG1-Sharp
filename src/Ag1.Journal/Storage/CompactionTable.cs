using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>compactions</c> projection.</summary>
internal sealed class CompactionTable : IDisposable
{
    private const string Columns =
        "compaction_id, session_id, state, stream_version, policy_revision, profile_id, prompt_digest, summary_ref, cut_seq, kept_from_seq, reason, reserved_seq, closed_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _findReserved;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _listReserved;
    private readonly SqliteCommand _listSession;
    private readonly SqliteCommand _listAll;

    public CompactionTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM compactions WHERE compaction_id = $id;", database.Connection).Declare("$id");
        _findReserved = new SqliteCommand(
            "SELECT " + Columns + " FROM compactions WHERE session_id = $session AND state = 'Reserved';", database.Connection).Declare("$session");
        _upsert = new SqliteCommand(
            "INSERT INTO compactions (" + Columns + ") VALUES ($id, $session, $state, $version, $policy, $profile, $prompt, $summary, $cut, $kept, $reason, $reserved, $closed) "
            + "ON CONFLICT (compaction_id) DO UPDATE SET state = excluded.state, summary_ref = excluded.summary_ref, cut_seq = excluded.cut_seq, "
            + "kept_from_seq = excluded.kept_from_seq, reason = excluded.reason, closed_seq = excluded.closed_seq;",
            database.Connection).Declare("$id", "$session", "$state", "$version", "$policy", "$profile", "$prompt", "$summary", "$cut", "$kept", "$reason", "$reserved", "$closed");
        _listReserved = new SqliteCommand("SELECT " + Columns + " FROM compactions WHERE state = 'Reserved' ORDER BY compaction_id;", database.Connection);
        _listSession = new SqliteCommand("SELECT " + Columns + " FROM compactions WHERE session_id = $session ORDER BY reserved_seq;", database.Connection).Declare("$session");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM compactions ORDER BY compaction_id;", database.Connection);
    }

    public CompactionRow? Find(CompactionId id)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", id).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>The session's compaction that is reserved, if one is.</summary>
    public CompactionRow? FindReserved(SessionId sessionId)
    {
        using SqliteDataReader reader = _database.Use(_findReserved).Bind("$session", sessionId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Write(CompactionRow row) =>
        _database.Use(_upsert)
            .Bind("$id", row.CompactionId)
            .Bind("$session", row.SessionId)
            .Bind("$state", StateText(row.State))
            .Bind("$version", row.StreamVersion)
            .Bind("$policy", row.PolicyRevision.Digest)
            .Bind("$profile", row.ProfileId)
            .Bind("$prompt", row.PromptDigest)
            .Bind("$summary", row.SummaryRef is { } summary ? TypedId.Format(summary) : null)
            .Bind("$cut", row.CutSeq)
            .Bind("$kept", row.KeptFromSeq)
            .Bind("$reason", row.Reason)
            .Bind("$reserved", row.ReservedSeq.Value)
            .Bind("$closed", row.ClosedSeq?.Value)
            .ExecuteNonQuery();

    /// <summary>Every reserved compaction, for recovery.</summary>
    public List<CompactionRow> ListReserved() => Read(_database.Use(_listReserved));

    public List<CompactionRow> ListSession(SessionId sessionId) => Read(_database.Use(_listSession).Bind("$session", sessionId));

    public List<CompactionRow> ListAll() => Read(_database.Use(_listAll));

    public void Dispose()
    {
        _find.Dispose();
        _findReserved.Dispose();
        _upsert.Dispose();
        _listReserved.Dispose();
        _listSession.Dispose();
        _listAll.Dispose();
    }

    /// <summary>The stored name of a state: the schema's vocabulary, in which a held compaction is <c>Reserved</c>.</summary>
    private static string StateText(CompactionState state) => state == CompactionState.Held ? "Reserved" : state.ToString();

    private static CompactionState ParseState(string text) => text switch
    {
        "Reserved" => CompactionState.Held,
        "Activated" => CompactionState.Activated,
        "Abandoned" => CompactionState.Abandoned,
        _ => throw new InvalidDataException($"Unknown compaction state '{text}'."),
    };

    private static List<CompactionRow> Read(SqliteCommand command)
    {
        var rows = new List<CompactionRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static CompactionRow Map(SqliteDataReader reader) => new(
        reader.GetId<CompactionId>(0),
        reader.GetId<SessionId>(1),
        ParseState(reader.GetString(2)),
        reader.GetInt64(3),
        reader.GetPolicyRevision(4),
        reader.GetString(5),
        reader.GetDigest(6),
        reader.IsDBNull(7) ? null : reader.GetId<ArtifactId>(7),
        reader.IsDBNull(8) ? null : reader.GetInt64(8),
        reader.IsDBNull(9) ? null : reader.GetInt64(9),
        reader.GetNullableString(10),
        reader.GetSeq(11),
        reader.GetNullableSeq(12));
}
