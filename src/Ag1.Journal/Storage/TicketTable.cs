using System.Globalization;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>tickets</c> projection.</summary>
internal sealed class TicketTable : IDisposable
{
    private const string Columns = "ticket_id, op_id, epoch, action_digest, issued_utc, expires_utc, consumed_seq, voided_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _consume;
    private readonly SqliteCommand _void;
    private readonly SqliteCommand _countLive;
    private readonly SqliteCommand _listLive;
    private readonly SqliteCommand _listAll;

    public TicketTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM tickets WHERE ticket_id = $id;", database.Connection).Declare("$id");
        _insert = new SqliteCommand(
            "INSERT INTO tickets (" + Columns + ") VALUES ($id, $op, $epoch, $action, $issued, $expires, NULL, NULL);",
            database.Connection).Declare("$id", "$op", "$epoch", "$action", "$issued", "$expires");
        _consume = new SqliteCommand(
            "UPDATE tickets SET consumed_seq = $seq WHERE ticket_id = $id AND consumed_seq IS NULL AND voided_seq IS NULL AND epoch = $epoch;",
            database.Connection).Declare("$id", "$epoch", "$seq");
        _void = new SqliteCommand(
            "UPDATE tickets SET voided_seq = $seq WHERE ticket_id = $id AND consumed_seq IS NULL AND voided_seq IS NULL;",
            database.Connection).Declare("$id", "$seq");
        _countLive = new SqliteCommand(
            "SELECT count(*) FROM tickets WHERE op_id = $op AND consumed_seq IS NULL AND voided_seq IS NULL;",
            database.Connection).Declare("$op");
        _listLive = new SqliteCommand(
            "SELECT " + Columns + " FROM tickets WHERE consumed_seq IS NULL AND voided_seq IS NULL ORDER BY ticket_id;",
            database.Connection);
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM tickets ORDER BY ticket_id;", database.Connection);
    }

    public TicketRow? Find(TicketId id)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$id", id).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Insert(TicketRow row) =>
        _database.Use(_insert)
            .Bind("$id", row.TicketId)
            .Bind("$op", row.OperationId)
            .Bind("$epoch", row.Epoch.Value)
            .Bind("$action", row.ActionDigest)
            .Bind("$issued", row.IssuedUtc)
            .Bind("$expires", row.ExpiresUtc)
            .ExecuteNonQuery();

    /// <summary>
    /// The durable single-use guard: marks the ticket consumed only if it is neither consumed nor voided and
    /// belongs to <paramref name="epoch"/>. Returns false when no row qualified (design spec §6.4, layer 2).
    /// </summary>
    public bool TryConsume(TicketId id, Epoch epoch, Seq seq) =>
        _database.Use(_consume).Bind("$id", id).Bind("$epoch", epoch.Value).Bind("$seq", seq.Value).ExecuteNonQuery() == 1;

    /// <summary>Voids the ticket only if it is neither consumed nor voided.</summary>
    public bool TryVoid(TicketId id, Seq seq) =>
        _database.Use(_void).Bind("$id", id).Bind("$seq", seq.Value).ExecuteNonQuery() == 1;

    /// <summary>Whether the operation has a ticket that is neither consumed nor voided.</summary>
    public bool HasLiveTicket(OperationId operationId) =>
        Convert.ToInt64(_database.Use(_countLive).Bind("$op", operationId).ExecuteScalar(), CultureInfo.InvariantCulture) > 0;

    /// <summary>Every ticket that is neither consumed nor voided, for recovery.</summary>
    public List<TicketRow> ListLive() => ReadAll(_listLive);

    public List<TicketRow> ListAll() => ReadAll(_listAll);

    public void Dispose()
    {
        _find.Dispose();
        _insert.Dispose();
        _consume.Dispose();
        _void.Dispose();
        _countLive.Dispose();
        _listLive.Dispose();
        _listAll.Dispose();
    }

    private List<TicketRow> ReadAll(SqliteCommand command)
    {
        var rows = new List<TicketRow>();
        using SqliteDataReader reader = _database.Use(command).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    private static TicketRow Map(SqliteDataReader reader) => new(
        reader.GetId<TicketId>(0),
        reader.GetId<OperationId>(1),
        reader.GetEpoch(2),
        reader.GetDigest(3),
        reader.GetInstant(4),
        reader.GetInstant(5),
        reader.GetNullableSeq(6),
        reader.GetNullableSeq(7));
}
