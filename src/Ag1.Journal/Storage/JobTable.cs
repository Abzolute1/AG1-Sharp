using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>jobs</c> projection.</summary>
internal sealed class JobTable : IDisposable
{
    private const string Columns = "job_id, session_id, op_id, command_digest, state, pid, exit_code, output_artifact_id, epoch, intent_utc, intent_seq, closed_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _countLive;
    private readonly SqliteCommand _countAll;
    private readonly SqliteCommand _listLive;
    private readonly SqliteCommand _listSession;
    private readonly SqliteCommand _listAll;

    public JobTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM jobs WHERE job_id = $id;", database.Connection).Declare("$id");
        _upsert = new SqliteCommand(
            "INSERT INTO jobs (" + Columns + ") VALUES ($id, $session, $op, $command, $state, $pid, $exit, $output, $epoch, $intent, $intentSeq, $closed) "
            + "ON CONFLICT (job_id) DO UPDATE SET state = excluded.state, pid = excluded.pid, exit_code = excluded.exit_code, "
            + "output_artifact_id = excluded.output_artifact_id, closed_seq = excluded.closed_seq;",
            database.Connection).Declare("$id", "$session", "$op", "$command", "$state", "$pid", "$exit", "$output", "$epoch", "$intent", "$intentSeq", "$closed");
        _countLive = new SqliteCommand("SELECT count(*) FROM jobs WHERE session_id = $session AND state IN ('Intent', 'Running');", database.Connection).Declare("$session");
        _countAll = new SqliteCommand("SELECT count(*) FROM jobs WHERE session_id = $session;", database.Connection).Declare("$session");
        _listLive = new SqliteCommand("SELECT " + Columns + " FROM jobs WHERE state IN ('Intent', 'Running') ORDER BY job_id;", database.Connection);
        _listSession = new SqliteCommand("SELECT " + Columns + " FROM jobs WHERE session_id = $session ORDER BY intent_seq;", database.Connection).Declare("$session");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM jobs ORDER BY job_id;", database.Connection);
    }

    public JobRow? Find(JobId jobId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", jobId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Write(JobRow row) =>
        _database.Use(_upsert)
            .Bind("$id", row.JobId)
            .Bind("$session", row.SessionId)
            .Bind("$op", row.OperationId)
            .Bind("$command", row.CommandDigest)
            .Bind("$state", row.State.ToString())
            .Bind("$pid", row.Pid)
            .Bind("$exit", row.ExitCode)
            .Bind("$output", row.OutputArtifact is { } output ? TypedId.Format(output) : null)
            .Bind("$epoch", row.Epoch.Value)
            .Bind("$intent", row.IntentUtc)
            .Bind("$intentSeq", row.IntentSeq.Value)
            .Bind("$closed", row.ClosedSeq?.Value)
            .ExecuteNonQuery();

    /// <summary>How many of the session's jobs are not exited or unknown.</summary>
    public int CountLive(SessionId sessionId) => (int)(long)_database.Use(_countLive).Bind("$session", sessionId).ExecuteScalar()!;

    /// <summary>How many job records the session has.</summary>
    public int CountAll(SessionId sessionId) => (int)(long)_database.Use(_countAll).Bind("$session", sessionId).ExecuteScalar()!;

    /// <summary>Every job, of every session, that is not exited or unknown: what recovery must mark unknown.</summary>
    public List<JobRow> ListLive() => Read(_database.Use(_listLive));

    public List<JobRow> ListSession(SessionId sessionId) => Read(_database.Use(_listSession).Bind("$session", sessionId));

    public List<JobRow> ListAll() => Read(_database.Use(_listAll));

    public void Dispose()
    {
        _find.Dispose();
        _upsert.Dispose();
        _countLive.Dispose();
        _countAll.Dispose();
        _listLive.Dispose();
        _listSession.Dispose();
        _listAll.Dispose();
    }

    private static List<JobRow> Read(SqliteCommand command)
    {
        var rows = new List<JobRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static JobRow Map(SqliteDataReader reader) => new(
        reader.GetId<JobId>(0),
        reader.GetId<SessionId>(1),
        reader.GetId<OperationId>(2),
        reader.GetDigest(3),
        reader.GetEnum<JobState>(4),
        reader.IsDBNull(5) ? null : reader.GetInt32(5),
        reader.IsDBNull(6) ? null : reader.GetInt32(6),
        reader.IsDBNull(7) ? null : reader.GetId<ArtifactId>(7),
        reader.GetEpoch(8),
        reader.GetInstant(9),
        reader.GetSeq(10),
        reader.GetNullableSeq(11));
}
