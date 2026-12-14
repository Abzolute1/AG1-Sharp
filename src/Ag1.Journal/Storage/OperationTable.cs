using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>operations</c> projection.</summary>
internal sealed class OperationTable : IDisposable
{
    private const string Columns = "op_id, session_id, kind, idempotency_key, state, effect, action_digest, result_digest, epoch_created, epoch_started, proposed_seq, last_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _findByKey;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _update;
    private readonly SqliteCommand _listLive;
    private readonly SqliteCommand _listAll;
    private readonly SqliteCommand _undoOutcome;
    private readonly SqliteCommand _setUndoOutcome;
    private readonly SqliteCommand _listUndoOutcomes;

    public OperationTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM operations WHERE op_id = $id;", database.Connection).Declare("$id");
        _findByKey = new SqliteCommand("SELECT " + Columns + " FROM operations WHERE idempotency_key = $key;", database.Connection).Declare("$key");
        _insert = new SqliteCommand(
            "INSERT INTO operations (" + Columns + ") VALUES ($id, $session, $kind, $key, $state, $effect, $action, $result, $created, $started, $proposed, $last);",
            database.Connection).Declare("$id", "$session", "$kind", "$key", "$state", "$effect", "$action", "$result", "$created", "$started", "$proposed", "$last");
        _update = new SqliteCommand(
            "UPDATE operations SET state = $state, effect = $effect, result_digest = $result, epoch_started = $started, last_seq = $last WHERE op_id = $id;",
            database.Connection).Declare("$id", "$state", "$effect", "$result", "$started", "$last");
        _listLive = new SqliteCommand(
            "SELECT " + Columns + " FROM operations WHERE state IN ('Proposed', 'AwaitingApproval', 'Authorized', 'Started') ORDER BY op_id;",
            database.Connection);
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM operations ORDER BY op_id;", database.Connection);
        _undoOutcome = new SqliteCommand("SELECT undo_outcome FROM operations WHERE op_id = $id;", database.Connection).Declare("$id");
        _setUndoOutcome = new SqliteCommand("UPDATE operations SET undo_outcome = $outcome WHERE op_id = $id;", database.Connection).Declare("$id", "$outcome");
        _listUndoOutcomes = new SqliteCommand("SELECT op_id, undo_outcome FROM operations ORDER BY op_id;", database.Connection);
    }

    /// <summary>How the undo of <paramref name="id"/> ended (<c>Completed</c> or <c>NotApplied</c>), or null when it was never undone (schema 6, D12).</summary>
    public string? UndoOutcomeOf(OperationId id) => _database.Use(_undoOutcome).Bind("$id", id).ExecuteScalar() as string;

    /// <summary>Records how the one undo of <paramref name="id"/> ended.</summary>
    public void SetUndoOutcome(OperationId id, string outcome) => _database.Use(_setUndoOutcome).Bind("$id", id).Bind("$outcome", outcome).ExecuteNonQuery();

    /// <summary>Every operation's undo outcome, for the rebuild's comparison.</summary>
    public List<RowLink> ListUndoOutcomes()
    {
        var links = new List<RowLink>();
        using SqliteDataReader reader = _database.Use(_listUndoOutcomes).ExecuteReader();
        while (reader.Read())
        {
            links.Add(new RowLink(reader.GetString(0), reader.GetNullableString(1)));
        }

        return links;
    }

    public OperationRow? Find(OperationId id)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", id).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public OperationRow? FindByIdempotencyKey(Sha256Digest key)
    {
        using SqliteDataReader reader = _database.Use(_findByKey).Bind("$key", key).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Insert(OperationRow row) =>
        _database.Use(_insert)
            .Bind("$id", row.OperationId)
            .Bind("$session", row.SessionId)
            .Bind("$kind", row.Kind)
            .Bind("$key", row.IdempotencyKey)
            .Bind("$state", row.State.ToString())
            .Bind("$effect", row.Effect.ToString())
            .Bind("$action", row.ActionDigest)
            .Bind("$result", row.ResultDigest)
            .Bind("$created", row.EpochCreated.Value)
            .Bind("$started", row.EpochStarted?.Value)
            .Bind("$proposed", row.ProposedSeq.Value)
            .Bind("$last", row.LastSeq.Value)
            .ExecuteNonQuery();

    public void Update(OperationRow row) =>
        _database.Use(_update)
            .Bind("$id", row.OperationId)
            .Bind("$state", row.State.ToString())
            .Bind("$effect", row.Effect.ToString())
            .Bind("$result", row.ResultDigest)
            .Bind("$started", row.EpochStarted?.Value)
            .Bind("$last", row.LastSeq.Value)
            .ExecuteNonQuery();

    /// <summary>Every operation that is not terminal, for recovery.</summary>
    public List<OperationRow> ListLive() => ReadAll(_listLive);

    public List<OperationRow> ListAll() => ReadAll(_listAll);

    public void Dispose()
    {
        _find.Dispose();
        _findByKey.Dispose();
        _insert.Dispose();
        _update.Dispose();
        _listLive.Dispose();
        _listAll.Dispose();
        _undoOutcome.Dispose();
        _setUndoOutcome.Dispose();
        _listUndoOutcomes.Dispose();
    }

    private List<OperationRow> ReadAll(SqliteCommand command)
    {
        var rows = new List<OperationRow>();
        using SqliteDataReader reader = _database.Use(command).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static OperationRow Map(SqliteDataReader reader) => new(
        reader.GetId<OperationId>(0),
        reader.GetId<SessionId>(1),
        reader.GetString(2),
        reader.GetDigest(3),
        reader.GetEnum<OperationState>(4),
        reader.GetEnum<EffectCertainty>(5),
        reader.GetDigest(6),
        reader.GetNullableDigest(7),
        reader.GetEpoch(8),
        reader.GetNullableEpoch(9),
        reader.GetSeq(10),
        reader.GetSeq(11));
}
