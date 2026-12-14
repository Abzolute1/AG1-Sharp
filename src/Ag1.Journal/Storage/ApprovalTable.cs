using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>approvals</c> projection.</summary>
internal sealed class ApprovalTable : IDisposable
{
    private const string Columns = "approval_id, op_id, state, action_digest, workspace_mutation_seq, policy_revision, requested_utc, request_expires_utc, granted_utc, grant_expires_utc, epoch, last_seq, subject, stream_id";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _update;
    private readonly SqliteCommand _consume;
    private readonly SqliteCommand _listPending;
    private readonly SqliteCommand _listAll;
    private readonly SqliteCommand _consumedFor;

    public ApprovalTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM approvals WHERE approval_id = $id;", database.Connection).Declare("$id");
        _insert = new SqliteCommand(
            "INSERT INTO approvals (" + Columns + ") VALUES ($id, $op, $state, $action, $mutations, $policy, $requested, $requestExpires, $granted, $grantExpires, $epoch, $last, $subject, $stream);",
            database.Connection).Declare("$id", "$op", "$state", "$action", "$mutations", "$policy", "$requested", "$requestExpires", "$granted", "$grantExpires", "$epoch", "$last", "$subject", "$stream");
        _update = new SqliteCommand(
            "UPDATE approvals SET state = $state, granted_utc = $granted, grant_expires_utc = $grantExpires, last_seq = $last WHERE approval_id = $id;",
            database.Connection).Declare("$id", "$state", "$granted", "$grantExpires", "$last");
        _consume = new SqliteCommand(
            "UPDATE approvals SET state = 'Consumed', last_seq = $last WHERE approval_id = $id AND state = 'Granted' AND epoch = $epoch;",
            database.Connection).Declare("$id", "$epoch", "$last");
        _listPending = new SqliteCommand(
            "SELECT " + Columns + " FROM approvals WHERE state IN ('Requested', 'Granted') ORDER BY approval_id;",
            database.Connection);
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM approvals ORDER BY approval_id;", database.Connection);
        _consumedFor = new SqliteCommand("SELECT count(*) FROM approvals WHERE op_id = $op AND state = 'Consumed';", database.Connection).Declare("$op");
    }

    public ApprovalRow? Find(ApprovalId id)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", id).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Insert(ApprovalRow row) =>
        _database.Use(_insert)
            .Bind("$id", row.ApprovalId)
            .Bind("$op", row.OperationId is { } operation ? TypedId.Format(operation) : null)
            .Bind("$state", row.State.ToString())
            .Bind("$action", row.ActionDigest)
            .Bind("$mutations", row.WorkspaceMutationSeq)
            .Bind("$policy", row.PolicyRevision.Digest)
            .Bind("$requested", row.RequestedUtc)
            .Bind("$requestExpires", row.RequestExpiresUtc)
            .Bind("$granted", row.GrantedUtc)
            .Bind("$grantExpires", row.GrantExpiresUtc)
            .Bind("$epoch", row.Epoch.Value)
            .Bind("$last", row.LastSeq.Value)
            .Bind("$subject", row.Subject)
            .Bind("$stream", row.Stream?.Value)
            .ExecuteNonQuery();

    public void Update(ApprovalRow row) =>
        _database.Use(_update)
            .Bind("$id", row.ApprovalId)
            .Bind("$state", row.State.ToString())
            .Bind("$granted", row.GrantedUtc)
            .Bind("$grantExpires", row.GrantExpiresUtc)
            .Bind("$last", row.LastSeq.Value)
            .ExecuteNonQuery();

    /// <summary>
    /// The durable single-use guard: marks the approval consumed only if it is still granted and belongs to
    /// <paramref name="epoch"/>. Returns false when no row qualified (design spec §6.4, layer 2).
    /// </summary>
    public bool TryConsume(ApprovalId id, Epoch epoch, Seq seq) =>
        _database.Use(_consume).Bind("$id", id).Bind("$epoch", epoch.Value).Bind("$last", seq.Value).ExecuteNonQuery() == 1;

    /// <summary>Every approval that is requested or granted, for recovery.</summary>
    public List<ApprovalRow> ListPending() => ReadAll(_listPending);

    public List<ApprovalRow> ListAll() => ReadAll(_listAll);

    /// <summary>Whether an approval of <paramref name="operation"/> was consumed, so that the user approved it.</summary>
    public bool WasApproved(OperationId operation) => (long)_database.Use(_consumedFor).Bind("$op", operation).ExecuteScalar()! > 0;

    public void Dispose()
    {
        _consumedFor.Dispose();
        _find.Dispose();
        _insert.Dispose();
        _update.Dispose();
        _consume.Dispose();
        _listPending.Dispose();
        _listAll.Dispose();
    }

    private List<ApprovalRow> ReadAll(SqliteCommand command)
    {
        var rows = new List<ApprovalRow>();
        using SqliteDataReader reader = _database.Use(command).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static ApprovalRow Map(SqliteDataReader reader) => new(
        reader.GetId<ApprovalId>(0),
        reader.IsDBNull(1) ? null : reader.GetId<OperationId>(1),
        reader.GetEnum<ApprovalState>(2),
        reader.GetDigest(3),
        reader.GetInt64(4),
        reader.GetPolicyRevision(5),
        reader.GetInstant(6),
        reader.GetInstant(7),
        reader.GetNullableInstant(8),
        reader.GetNullableInstant(9),
        reader.GetEpoch(10),
        reader.GetSeq(11))
    {
        Subject = reader.GetString(12),
        Stream = reader.IsDBNull(13) ? null : StreamId.Parse(reader.GetString(13)),
    };
}
