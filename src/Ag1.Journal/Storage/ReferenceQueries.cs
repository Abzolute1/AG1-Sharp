using Ag1.Domain.Ids;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>
/// What the goal rules need to know of a goal's operations, jobs and guard: whether an operation of it that can change
/// the workspace has started, after which no receipt of the goal is a baseline (audit of 2026-12-02, G3); how many of
/// its background jobs are still live, while which it cannot commit (G12); and how many guard blocks are live (G11).
/// </summary>
internal sealed class ReferenceQueries : IDisposable
{
    /// <summary>
    /// The operation kinds that can change the workspace: the model's <c>write</c>, <c>edit</c>, <c>shell</c> and
    /// <c>job</c>, a subagent's <c>task</c>, an <c>mcp_call</c> whose server may write it, and the owner's undo.
    /// A <c>check</c> is not one: its own run is judged by the revisions its receipt carries.
    /// </summary>
    public const string ChangingKinds = "'write', 'edit', 'shell', 'job', 'task', 'mcp_call', 'undo.restore'";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _mutated;
    private readonly SqliteCommand _writesOnly;
    private readonly SqliteCommand _liveJobs;
    private readonly SqliteCommand _blocks;
    private readonly SqliteCommand _oldestActive;

    public ReferenceQueries(JournalDatabase database)
    {
        _database = database;
        _mutated = new SqliteCommand(
            "SELECT count(*) FROM operations WHERE goal_id = $id AND kind IN (" + ChangingKinds + ") AND epoch_started IS NOT NULL;",
            database.Connection).Declare("$id");
        _writesOnly = new SqliteCommand(
            "SELECT count(*) FROM operations WHERE goal_id = $id AND kind IN ('write', 'edit') AND epoch_started IS NOT NULL;",
            database.Connection).Declare("$id");
        _liveJobs = new SqliteCommand(
            "SELECT count(*) FROM jobs WHERE state IN ('Intent', 'Running') AND op_id IN (SELECT op_id FROM operations WHERE goal_id = $id);",
            database.Connection).Declare("$id");
        _blocks = new SqliteCommand(
            "SELECT observed_utc, cleared_seq FROM guard_observations WHERE session_id = $session AND blocked = 1 ORDER BY observation_seq DESC LIMIT 64;",
            database.Connection).Declare("$session");
        _oldestActive = new SqliteCommand(
            "SELECT entry_id FROM task_entries WHERE session_id = $session AND status = 'Active' ORDER BY updated_seq, entry_id LIMIT 3;",
            database.Connection).Declare("$session");
    }

    /// <summary>Whether an operation of the goal that can change the workspace has started, after which no receipt is a baseline.</summary>
    public bool GoalMutated(GoalId goalId) => (long)_database.Use(_mutated).Bind("$id", goalId).ExecuteScalar()! > 0;

    /// <summary>
    /// Whether a <c>write</c> or <c>edit</c> of the goal has started: the rule before the audit of 2026-12-02, which the
    /// events recorded under it still meet when projections are rebuilt.
    /// </summary>
    public bool GoalWritten(GoalId goalId) => (long)_database.Use(_writesOnly).Bind("$id", goalId).ExecuteScalar()! > 0;

    /// <summary>How many background jobs started by operations of the goal are intended or running (G12).</summary>
    public int LiveJobs(GoalId goalId) => (int)(long)_database.Use(_liveJobs).Bind("$id", goalId).ExecuteScalar()!;

    /// <summary>
    /// How many of the session's latest 64 blocks of the repetition guard are live at <paramref name="now"/> (G11): not
    /// cleared by a change of their target, and within <paramref name="freshness"/> of it.
    /// </summary>
    public int LiveBlocks(SessionId sessionId, DateTimeOffset now, TimeSpan freshness)
    {
        int live = 0;
        using SqliteDataReader reader = _database.Use(_blocks).Bind("$session", sessionId).ExecuteReader();
        while (reader.Read())
        {
            live += reader.IsDBNull(1) && reader.GetInstant(0) >= now - freshness ? 1 : 0;
        }

        return live;
    }

    /// <summary>The session's active task-state entries changed longest ago, at most three: what a full task state suggests looking at (G14).</summary>
    public List<string> OldestActive(SessionId sessionId)
    {
        var ids = new List<string>();
        using SqliteDataReader reader = _database.Use(_oldestActive).Bind("$session", sessionId).ExecuteReader();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    public void Dispose()
    {
        _oldestActive.Dispose();
        _mutated.Dispose();
        _writesOnly.Dispose();
        _liveJobs.Dispose();
        _blocks.Dispose();
    }
}
