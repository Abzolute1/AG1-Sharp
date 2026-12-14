using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>
/// Reads and writes the <c>goals</c> projection, a session's active goal (<c>sessions.goal_id</c>) and the goal an
/// operation runs under (<c>operations.goal_id</c>).
/// </summary>
internal sealed class GoalTable : IDisposable
{
    private const string Columns =
        "goal_id, session_id, phase, mode, objective, criteria, allow_test_changes, budget_tokens, budget_wall_clock_ms, budget_tool_calls, "
        + "budget_model_requests, verifier_config_digest, verifiers, baseline_manifest, source_revision, started_utc, stall_reason, stall_triple, "
        + "stall_count, guard_blocks, started_seq, outcome_seq, last_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _active;
    private readonly SqliteCommand _upsert;
    private readonly SqliteCommand _setSessionGoal;
    private readonly SqliteCommand _tag;
    private readonly SqliteCommand _operationGoal;
    private readonly SqliteCommand _pending;
    private readonly SqliteCommand _listAll;
    private readonly SqliteCommand _listSessionGoals;
    private readonly SqliteCommand _listOperationGoals;
    private readonly SqliteCommand _latest;
    private readonly SqliteCommand _lastChange;
    private readonly SqliteCommand _turns;

    public GoalTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM goals WHERE goal_id = $id;", database.Connection).Declare("$id");
        _active = new SqliteCommand(
            "SELECT " + Columns + " FROM goals WHERE goal_id = (SELECT goal_id FROM sessions WHERE session_id = $session);", database.Connection).Declare("$session");
        _upsert = new SqliteCommand(
            "INSERT INTO goals (" + Columns + ") VALUES ($id, $session, $phase, $mode, $objective, $criteria, $allow, $tokens, $wall, $tools, $requests, "
            + "$config, $verifiers, $manifest, $revision, $started, $stallReason, $triple, $count, $blocks, $startedSeq, $outcome, $last) "
            + "ON CONFLICT (goal_id) DO UPDATE SET phase = excluded.phase, budget_tokens = excluded.budget_tokens, budget_wall_clock_ms = excluded.budget_wall_clock_ms, "
            + "budget_tool_calls = excluded.budget_tool_calls, budget_model_requests = excluded.budget_model_requests, stall_reason = excluded.stall_reason, stall_triple = excluded.stall_triple, "
            + "stall_count = excluded.stall_count, guard_blocks = excluded.guard_blocks, outcome_seq = excluded.outcome_seq, last_seq = excluded.last_seq;",
            database.Connection).Declare(
                "$id", "$session", "$phase", "$mode", "$objective", "$criteria", "$allow", "$tokens", "$wall", "$tools", "$requests", "$config", "$verifiers",
                "$manifest", "$revision", "$started", "$stallReason", "$triple", "$count", "$blocks", "$startedSeq", "$outcome", "$last");
        _setSessionGoal = new SqliteCommand("UPDATE sessions SET goal_id = $goal WHERE session_id = $session;", database.Connection).Declare("$session", "$goal");
        _tag = new SqliteCommand("UPDATE operations SET goal_id = $goal WHERE op_id = $op;", database.Connection).Declare("$op", "$goal");
        _operationGoal = new SqliteCommand("SELECT goal_id FROM operations WHERE op_id = $op;", database.Connection).Declare("$op");
        _pending = new SqliteCommand(
            "SELECT count(*) FROM operations WHERE goal_id = $goal AND state IN ('Proposed', 'AwaitingApproval', 'Authorized', 'Started') "
            + "AND NOT (kind = 'complete' AND state = 'Started');",
            database.Connection).Declare("$goal");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM goals ORDER BY goal_id;", database.Connection);
        _listSessionGoals = new SqliteCommand("SELECT session_id, goal_id FROM sessions ORDER BY session_id;", database.Connection);
        _listOperationGoals = new SqliteCommand("SELECT op_id, goal_id FROM operations ORDER BY op_id;", database.Connection);
        _latest = new SqliteCommand(
            "SELECT " + Columns + " FROM goals WHERE session_id = $session ORDER BY started_seq DESC LIMIT 1;", database.Connection).Declare("$session");
        _lastChange = new SqliteCommand(
            "SELECT coalesce(max(proposed_seq), 0) FROM operations WHERE session_id = $session AND goal_id = $goal "
            + "AND kind IN ('write', 'edit', 'shell', 'job', 'task', 'mcp_call', 'undo.restore') AND state IN ('Started', 'Succeeded', 'Failed', 'Cancelled');",
            database.Connection).Declare("$session", "$goal");
        _turns = new SqliteCommand(
            "SELECT count(*), (SELECT outcome FROM turns WHERE session_id = $session AND state = 'Ended' AND ended_seq > $started AND started_seq < $before "
            + "ORDER BY ended_seq DESC LIMIT 1) FROM turns WHERE session_id = $session AND (ended_seq IS NULL OR ended_seq > $started) AND started_seq < $before;",
            database.Connection).Declare("$session", "$started", "$before");
    }

    public GoalRow? Find(GoalId goalId)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", goalId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>The session's active goal, the one <c>sessions.goal_id</c> names: set at its start, cleared when it completes or is abandoned.</summary>
    public GoalRow? Active(SessionId sessionId)
    {
        using SqliteDataReader reader = _database.Use(_active).Bind("$session", sessionId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>Inserts a goal, or writes every changeable column of an existing one: its limits too, which a resume may change (row D-P8-115).</summary>
    public void Write(GoalRow row) =>
        _database.Use(_upsert)
            .Bind("$id", row.GoalId)
            .Bind("$session", row.SessionId)
            .Bind("$phase", row.Phase.ToString())
            .Bind("$mode", row.Mode.ToString())
            .Bind("$objective", row.Objective)
            .Bind("$criteria", row.Criteria)
            .Bind("$allow", row.AllowTestChanges ? 1 : 0)
            .Bind("$tokens", row.Budgets.Tokens)
            .Bind("$wall", row.Budgets.WallClockMs)
            .Bind("$tools", row.Budgets.ToolCalls)
            .Bind("$requests", row.Budgets.ModelRequests)
            .Bind("$config", row.VerifierConfigDigest)
            .Bind("$verifiers", row.Verifiers)
            .Bind("$manifest", row.BaselineManifest)
            .Bind("$revision", row.SourceRevision)
            .Bind("$started", row.StartedUtc)
            .Bind("$stallReason", row.StallReason?.ToString())
            .Bind("$triple", row.StallTriple)
            .Bind("$count", row.StallCount)
            .Bind("$blocks", row.GuardBlocks)
            .Bind("$startedSeq", row.StartedSeq.Value)
            .Bind("$outcome", row.OutcomeSeq?.Value)
            .Bind("$last", row.LastSeq.Value)
            .ExecuteNonQuery();

    /// <summary>Records <paramref name="goalId"/> as the session's active goal, or none.</summary>
    public void SetSessionGoal(SessionId sessionId, GoalId? goalId) =>
        _database.Use(_setSessionGoal).Bind("$session", sessionId).Bind("$goal", goalId is { } goal ? TypedId.Format(goal) : null).ExecuteNonQuery();

    /// <summary>Records that <paramref name="operation"/> runs under <paramref name="goalId"/>.</summary>
    public void Tag(OperationId operation, GoalId goalId) => _database.Use(_tag).Bind("$op", operation).Bind("$goal", goalId).ExecuteNonQuery();

    /// <summary>The goal <paramref name="operation"/> runs under, when it runs under one.</summary>
    public GoalId? GoalOf(OperationId operation) =>
        _database.Use(_operationGoal).Bind("$op", operation).ExecuteScalar() is string text ? GoalId.Parse(text) : null;

    /// <summary>How many operations of the goal have not ended, its started <c>complete</c> operation not counted (completion check 1).</summary>
    public int CountPending(GoalId goalId) => (int)(long)_database.Use(_pending).Bind("$goal", goalId).ExecuteScalar()!;

    /// <summary>The session's latest goal, active or ended, by the order of their starts (plan revision 165, row D-P8-87).</summary>
    public GoalRow? Latest(SessionId sessionId)
    {
        using SqliteDataReader reader = _database.Use(_latest).Bind("$session", sessionId).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>
    /// The sequence number at which the goal's latest started operation that can change the workspace was proposed; 0 when none was
    /// (row D-P8-87). A receipt whose check was proposed before it no longer stands for the files.
    /// </summary>
    public long LastChange(SessionId sessionId, GoalId goalId) =>
        (long)_database.Use(_lastChange).Bind("$session", sessionId).Bind("$goal", goalId).ExecuteScalar()!;

    /// <summary>
    /// How many turns of the session ran while the goal was at work, the one that started it included, and how the latest of them that
    /// ended ended; null when none has (plan revision 171, row D-P8-93).
    /// </summary>
    public (int Count, TurnOutcome? Last) Turns(GoalRow goal)
    {
        long before = goal.OutcomeSeq is { } outcome ? outcome.Value : long.MaxValue;
        using SqliteDataReader reader = _database.Use(_turns).Bind("$session", goal.SessionId).Bind("$started", goal.StartedSeq.Value).Bind("$before", before).ExecuteReader();
        reader.Read();
        return ((int)reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetEnum<TurnOutcome>(1));
    }

    public List<GoalRow> ListAll()
    {
        var rows = new List<GoalRow>();
        using SqliteDataReader reader = _database.Use(_listAll).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    /// <summary>Every session's active goal, for the rebuild's comparison.</summary>
    public List<RowLink> ListSessionGoals() => Links(_listSessionGoals);

    /// <summary>Every operation's goal, for the rebuild's comparison.</summary>
    public List<RowLink> ListOperationGoals() => Links(_listOperationGoals);

    public void Dispose()
    {
        _find.Dispose();
        _active.Dispose();
        _upsert.Dispose();
        _setSessionGoal.Dispose();
        _tag.Dispose();
        _operationGoal.Dispose();
        _pending.Dispose();
        _listAll.Dispose();
        _listSessionGoals.Dispose();
        _listOperationGoals.Dispose();
        _latest.Dispose();
        _lastChange.Dispose();
        _turns.Dispose();
    }

    private List<RowLink> Links(SqliteCommand command)
    {
        var links = new List<RowLink>();
        using SqliteDataReader reader = _database.Use(command).ExecuteReader();
        while (reader.Read())
        {
            links.Add(new RowLink(reader.GetString(0), reader.GetNullableString(1)));
        }

        return links;
    }

    private static GoalRow Map(SqliteDataReader reader) => new(
        reader.GetId<GoalId>(0),
        reader.GetId<SessionId>(1),
        reader.GetEnum<GoalPhase>(2),
        reader.GetEnum<GoalMode>(3),
        reader.GetString(4),
        reader.GetString(5),
        reader.GetInt32(6) != 0,
        new GoalBudgets(reader.GetInt64(7), reader.GetInt64(8), reader.GetInt32(9), reader.GetInt32(10)),
        reader.GetDigest(11),
        reader.GetString(12),
        reader.GetDigest(13),
        reader.GetDigest(14),
        reader.GetInstant(15),
        reader.IsDBNull(16) ? null : reader.GetEnum<StallReason>(16),
        reader.GetNullableDigest(17),
        reader.GetInt32(18),
        reader.GetInt32(19),
        reader.GetSeq(20),
        reader.GetNullableSeq(21),
        reader.GetSeq(22));
}
