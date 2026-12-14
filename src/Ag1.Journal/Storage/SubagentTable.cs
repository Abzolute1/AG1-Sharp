using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>
/// Reads and writes the <c>subagents</c> and <c>subagent_checkpoints</c> projections. A child without a limit of turns (row D-P8-124)
/// has <c>limit_turns_none</c> set and the largest limit a parent may give in <c>limit_turns</c>, whose check admits no more
/// (<see cref="SchemaVersionFourteen"/>).
/// </summary>
internal sealed class SubagentTable : IDisposable
{
    private const string Columns =
        "subagent_id, parent_session_id, parent_op_id, child_session_id, profile, state, run, turns, limit_turns, limit_wall_clock_ms, limit_tokens, "
        + "result_artifact_id, summary, epoch_last_active, spawned_seq, last_seq, limit_turns_none";

    private const string CheckpointColumns = "subagent_id, checkpoint_no, run, turn, summary, evidence_refs, seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _countRunning;
    private readonly SqliteCommand _listRunning;
    private readonly SqliteCommand _listParent;
    private readonly SqliteCommand _listAll;
    private readonly SqliteCommand _insertCheckpoint;
    private readonly SqliteCommand _countCheckpoints;
    private readonly SqliteCommand _listCheckpoints;
    private readonly SqliteCommand _listAllCheckpoints;

    public SubagentTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM subagents WHERE subagent_id = $id;", database.Connection).Declare("$id");
        _upsert = new SqliteCommand(
            "INSERT INTO subagents (" + Columns + ") VALUES ($id, $parent, $op, $child, $profile, $state, $run, $turns, $limitTurns, $limitWall, $limitTokens, "
            + "$result, $summary, $epoch, $spawned, $last, $noTurnLimit) "
            + "ON CONFLICT (subagent_id) DO UPDATE SET state = excluded.state, run = excluded.run, turns = excluded.turns, "
            + "result_artifact_id = excluded.result_artifact_id, summary = excluded.summary, epoch_last_active = excluded.epoch_last_active, last_seq = excluded.last_seq;",
            database.Connection).Declare(
                "$id", "$parent", "$op", "$child", "$profile", "$state", "$run", "$turns", "$limitTurns", "$limitWall", "$limitTokens", "$result", "$summary", "$epoch", "$spawned", "$last", "$noTurnLimit");
        _countRunning = new SqliteCommand(
            "SELECT count(*) FROM subagents WHERE parent_session_id = $parent AND state IN ('Spawned', 'Running', 'Checkpointed');", database.Connection).Declare("$parent");
        _listRunning = new SqliteCommand("SELECT " + Columns + " FROM subagents WHERE state IN ('Running', 'Checkpointed') ORDER BY subagent_id;", database.Connection);
        _listParent = new SqliteCommand("SELECT " + Columns + " FROM subagents WHERE parent_session_id = $parent ORDER BY spawned_seq;", database.Connection).Declare("$parent");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM subagents ORDER BY subagent_id;", database.Connection);
        _insertCheckpoint = new SqliteCommand(
            "INSERT INTO subagent_checkpoints (" + CheckpointColumns + ") VALUES ($id, $no, $run, $turn, $summary, $refs, $seq);",
            database.Connection).Declare("$id", "$no", "$run", "$turn", "$summary", "$refs", "$seq");
        _countCheckpoints = new SqliteCommand("SELECT count(*) FROM subagent_checkpoints WHERE subagent_id = $id;", database.Connection).Declare("$id");
        _listCheckpoints = new SqliteCommand(
            "SELECT " + CheckpointColumns + " FROM subagent_checkpoints WHERE subagent_id = $id ORDER BY checkpoint_no;", database.Connection).Declare("$id");
        _listAllCheckpoints = new SqliteCommand("SELECT " + CheckpointColumns + " FROM subagent_checkpoints ORDER BY subagent_id, checkpoint_no;", database.Connection);
    }

    public SubagentRow? Find(SubagentId id)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", id).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Write(SubagentRow row) =>
        _database.Use(_upsert)
            .Bind("$id", row.SubagentId)
            .Bind("$parent", row.ParentSessionId)
            .Bind("$op", row.ParentOperationId)
            .Bind("$child", row.ChildSessionId)
            .Bind("$profile", row.Profile.ToString())
            .Bind("$state", row.State.ToString())
            .Bind("$run", row.Run)
            .Bind("$turns", row.Turns)
            .Bind("$limitTurns", row.Limits.LimitsTurns ? row.Limits.Turns : Projection.SubagentRules.MaxTurns)
            .Bind("$limitWall", row.Limits.WallClockMs)
            .Bind("$limitTokens", row.Limits.Tokens)
            .Bind("$result", row.ResultArtifactId is { } result ? TypedId.Format(result) : null)
            .Bind("$summary", row.Summary)
            .Bind("$epoch", row.EpochLastActive.Value)
            .Bind("$spawned", row.SpawnedSeq.Value)
            .Bind("$last", row.LastSeq.Value)
            .Bind("$noTurnLimit", row.Limits.LimitsTurns ? 0 : 1)
            .ExecuteNonQuery();

    /// <summary>How many children of the parent are spawned or running: those that count against its limit.</summary>
    public int CountRunning(SessionId parent) => (int)(long)_database.Use(_countRunning).Bind("$parent", parent).ExecuteScalar()!;

    /// <summary>Every child running or checkpointed, for recovery.</summary>
    public List<SubagentRow> ListRunning() => Read(_database.Use(_listRunning));

    public List<SubagentRow> ListParent(SessionId parent) => Read(_database.Use(_listParent).Bind("$parent", parent));

    public List<SubagentRow> ListAll() => Read(_database.Use(_listAll));

    public void AddCheckpoint(SubagentCheckpointRow row) =>
        _database.Use(_insertCheckpoint)
            .Bind("$id", row.SubagentId)
            .Bind("$no", row.CheckpointNo)
            .Bind("$run", row.Run)
            .Bind("$turn", row.Turn)
            .Bind("$summary", row.Summary)
            .Bind("$refs", row.EvidenceRefs)
            .Bind("$seq", row.Seq.Value)
            .ExecuteNonQuery();

    public int CountCheckpoints(SubagentId id) => (int)(long)_database.Use(_countCheckpoints).Bind("$id", id).ExecuteScalar()!;

    public List<SubagentCheckpointRow> ListCheckpoints(SubagentId id) => ReadCheckpoints(_database.Use(_listCheckpoints).Bind("$id", id));

    public List<SubagentCheckpointRow> ListAllCheckpoints() => ReadCheckpoints(_database.Use(_listAllCheckpoints));

    public void Dispose()
    {
        _find.Dispose();
        _upsert.Dispose();
        _countRunning.Dispose();
        _listRunning.Dispose();
        _listParent.Dispose();
        _listAll.Dispose();
        _insertCheckpoint.Dispose();
        _countCheckpoints.Dispose();
        _listCheckpoints.Dispose();
        _listAllCheckpoints.Dispose();
    }

    private static List<SubagentRow> Read(SqliteCommand command)
    {
        var rows = new List<SubagentRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static List<SubagentCheckpointRow> ReadCheckpoints(SqliteCommand command)
    {
        var rows = new List<SubagentCheckpointRow>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new SubagentCheckpointRow(
                reader.GetId<SubagentId>(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetString(4), reader.GetString(5), reader.GetSeq(6)));
        }

        return rows;
    }

    private static SubagentRow Map(SqliteDataReader reader) => new(
        reader.GetId<SubagentId>(0),
        reader.GetId<SessionId>(1),
        reader.GetId<OperationId>(2),
        reader.GetId<SessionId>(3),
        reader.GetEnum<SubagentProfile>(4),
        reader.GetEnum<SubagentState>(5),
        reader.GetInt32(6),
        reader.GetInt32(7),
        new SubagentLimits(reader.GetInt64(16) == 0 ? reader.GetInt32(8) : SubagentLimits.NoLimitCount, reader.GetInt64(9), reader.GetInt64(10)),
        reader.IsDBNull(11) ? null : reader.GetId<ArtifactId>(11),
        reader.GetNullableString(12),
        reader.GetEpoch(13),
        reader.GetSeq(14),
        reader.GetSeq(15));
}
