using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>sessions</c> projection.</summary>
internal sealed class SessionTable : IDisposable
{
    private const string Columns = "session_id, workspace_id, state, workspace_mutation_seq, policy_revision, epoch_last_active, created_seq, last_seq, tainted, context_key, ledger_seq, context_messages, mode, parent_session_id, subagent_id, access";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _update;
    private readonly SqliteCommand _listOpen;
    private readonly SqliteCommand _listAll;

    public SessionTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM sessions WHERE session_id = $id;", database.Connection).Declare("$id");
        _insert = new SqliteCommand(
            "INSERT INTO sessions (" + Columns + ") VALUES ($id, $workspace, $state, $mutations, $policy, $epoch, $created, $last, $tainted, $key, $ledger, $messages, $mode, $parent, $subagent, $access);",
            database.Connection).Declare("$id", "$workspace", "$state", "$mutations", "$policy", "$epoch", "$created", "$last", "$tainted", "$key", "$ledger", "$messages", "$mode", "$parent", "$subagent", "$access");
        _update = new SqliteCommand(
            "UPDATE sessions SET state = $state, workspace_mutation_seq = $mutations, policy_revision = $policy, epoch_last_active = $epoch, last_seq = $last, tainted = $tainted, context_key = $key, ledger_seq = $ledger, context_messages = $messages, mode = $mode, access = $access WHERE session_id = $id;",
            database.Connection).Declare("$id", "$state", "$mutations", "$policy", "$epoch", "$last", "$tainted", "$key", "$ledger", "$messages", "$mode", "$access");
        _listOpen = new SqliteCommand("SELECT " + Columns + " FROM sessions WHERE state <> 'Closed' ORDER BY session_id;", database.Connection);
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM sessions ORDER BY session_id;", database.Connection);
    }

    public SessionRow? Find(SessionId id)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", id).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Insert(SessionRow row) =>
        _database.Use(_insert)
            .Bind("$id", row.SessionId)
            .Bind("$workspace", row.WorkspaceId)
            .Bind("$state", row.State.ToString())
            .Bind("$mutations", row.WorkspaceMutationSeq)
            .Bind("$policy", row.PolicyRevision.Digest)
            .Bind("$epoch", row.EpochLastActive.Value)
            .Bind("$created", row.CreatedSeq.Value)
            .Bind("$last", row.LastSeq.Value)
            .Bind("$tainted", row.Tainted ? 1 : 0)
            .Bind("$key", row.ContextKey)
            .Bind("$ledger", row.LedgerSeq.Value)
            .Bind("$messages", row.ContextMessages)
            .Bind("$mode", ModeColumn(row.Mode))
            .Bind("$access", AccessColumn(row.Mode))
            .Bind("$parent", row.ParentSessionId is { } parent ? TypedId.Format(parent) : null)
            .Bind("$subagent", row.SubagentId is { } subagent ? TypedId.Format(subagent) : null)
            .ExecuteNonQuery();

    public void Update(SessionRow row) =>
        _database.Use(_update)
            .Bind("$id", row.SessionId)
            .Bind("$state", row.State.ToString())
            .Bind("$mutations", row.WorkspaceMutationSeq)
            .Bind("$policy", row.PolicyRevision.Digest)
            .Bind("$epoch", row.EpochLastActive.Value)
            .Bind("$last", row.LastSeq.Value)
            .Bind("$tainted", row.Tainted ? 1 : 0)
            .Bind("$key", row.ContextKey)
            .Bind("$ledger", row.LedgerSeq.Value)
            .Bind("$messages", row.ContextMessages)
            .Bind("$mode", ModeColumn(row.Mode))
            .Bind("$access", AccessColumn(row.Mode))
            .ExecuteNonQuery();

    /// <summary>Every session that is not closed, for recovery.</summary>
    public List<SessionRow> ListOpen() => ReadAll(_listOpen);

    public List<SessionRow> ListAll() => ReadAll(_listAll);

    public void Dispose()
    {
        _find.Dispose();
        _insert.Dispose();
        _update.Dispose();
        _listOpen.Dispose();
        _listAll.Dispose();
    }

    private List<SessionRow> ReadAll(SqliteCommand command)
    {
        var rows = new List<SessionRow>();
        using SqliteDataReader reader = _database.Use(command).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    /// <summary>The <c>mode</c> column of a level: the three modes of version 5; null for Standard and Full access, which <c>access</c> holds (schema 11).</summary>
    internal static string? ModeColumn(SessionMode? mode) => mode is SessionMode.Standard or SessionMode.FullAccess ? null : mode?.ToString();

    /// <summary>The <c>access</c> column of a level (schema 11): Standard or Full access; null for every other.</summary>
    internal static string? AccessColumn(SessionMode? mode) => mode is SessionMode.Standard or SessionMode.FullAccess ? mode.ToString() : null;

    /// <summary>A session's level from its two columns: <c>access</c> when it is set, else <c>mode</c>.</summary>
    internal static SessionMode? ModeOf(SqliteDataReader reader, int mode, int access) =>
        !reader.IsDBNull(access) ? reader.GetEnum<SessionMode>(access) : reader.IsDBNull(mode) ? null : reader.GetEnum<SessionMode>(mode);

    private static SessionRow Map(SqliteDataReader reader) => new(
        reader.GetId<SessionId>(0),
        reader.GetId<WorkspaceId>(1),
        reader.GetEnum<Ag1.Domain.StateMachines.SessionState>(2),
        reader.GetInt64(3),
        reader.GetPolicyRevision(4),
        reader.GetEpoch(5),
        reader.GetSeq(6),
        reader.GetSeq(7),
        reader.GetInt32(8) != 0,
        reader.GetNullableDigest(9),
        reader.GetSeq(10),
        reader.GetInt64(11),
        ModeOf(reader, 12, 15),
        reader.IsDBNull(13) ? null : reader.GetId<SessionId>(13),
        reader.IsDBNull(14) ? null : reader.GetId<SubagentId>(14));
}
