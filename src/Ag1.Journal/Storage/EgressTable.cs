using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>egress_requests</c> projection.</summary>
internal sealed class EgressTable : IDisposable
{
    private const string Columns = "op_id, request_seq, state, method, origin, url_sha256, body_sha256, body_bytes, remote_address, status, response_sha256, response_bytes, truncated, reason, requested_seq, closed_seq";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _close;
    private readonly SqliteCommand _lastSeq;
    private readonly SqliteCommand _listAll;

    public EgressTable(JournalDatabase database)
    {
        _database = database;
        _find = new SqliteCommand("SELECT " + Columns + " FROM egress_requests WHERE op_id = $op AND request_seq = $seq;", database.Connection).Declare("$op", "$seq");
        _insert = new SqliteCommand(
            "INSERT INTO egress_requests (" + Columns + ") VALUES ($op, $seq, $state, $method, $origin, $url, $body, $bodyBytes, $address, $status, $response, $responseBytes, $truncated, $reason, $requested, $closed);",
            database.Connection).Declare("$op", "$seq", "$state", "$method", "$origin", "$url", "$body", "$bodyBytes", "$address", "$status", "$response", "$responseBytes", "$truncated", "$reason", "$requested", "$closed");
        _close = new SqliteCommand(
            "UPDATE egress_requests SET state = $state, remote_address = $address, status = $status, response_sha256 = $response, response_bytes = $responseBytes, truncated = $truncated, reason = $reason, closed_seq = $closed WHERE op_id = $op AND request_seq = $seq AND state = 'Requested';",
            database.Connection).Declare("$op", "$seq", "$state", "$address", "$status", "$response", "$responseBytes", "$truncated", "$reason", "$closed");
        _lastSeq = new SqliteCommand("SELECT COALESCE(MAX(request_seq), 0) FROM egress_requests WHERE op_id = $op;", database.Connection).Declare("$op");
        _listAll = new SqliteCommand("SELECT " + Columns + " FROM egress_requests ORDER BY op_id, request_seq;", database.Connection);
    }

    public EgressRow? Find(OperationId operationId, int requestSeq)
    {
        using SqliteDataReader reader = _database.Use(_find).Bind("$op", operationId).Bind("$seq", requestSeq).ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    /// <summary>The number of the operation's last request; 0 when it has made none.</summary>
    public int LastSeq(OperationId operationId) =>
        (int)(long)_database.Use(_lastSeq).Bind("$op", operationId).ExecuteScalar()!;

    public void Insert(EgressRow row) =>
        _database.Use(_insert)
            .Bind("$op", row.OperationId)
            .Bind("$seq", row.RequestSeq)
            .Bind("$state", row.State.ToString())
            .Bind("$method", row.Method)
            .Bind("$origin", row.Origin)
            .Bind("$url", row.UrlSha256)
            .Bind("$body", row.BodySha256)
            .Bind("$bodyBytes", row.BodyBytes)
            .Bind("$address", row.RemoteAddress)
            .Bind("$status", row.Status)
            .Bind("$response", row.ResponseSha256)
            .Bind("$responseBytes", row.ResponseBytes)
            .Bind("$truncated", Flag(row.Truncated))
            .Bind("$reason", row.Reason)
            .Bind("$requested", row.RequestedSeq.Value)
            .Bind("$closed", row.ClosedSeq?.Value)
            .ExecuteNonQuery();

    /// <summary>Closes a request that is still open with the state and the values of <paramref name="row"/>. False when none was open.</summary>
    public bool TryClose(EgressRow row) =>
        _database.Use(_close)
            .Bind("$op", row.OperationId)
            .Bind("$seq", row.RequestSeq)
            .Bind("$state", row.State.ToString())
            .Bind("$address", row.RemoteAddress)
            .Bind("$status", row.Status)
            .Bind("$response", row.ResponseSha256)
            .Bind("$responseBytes", row.ResponseBytes)
            .Bind("$truncated", Flag(row.Truncated))
            .Bind("$reason", row.Reason)
            .Bind("$closed", row.ClosedSeq?.Value)
            .ExecuteNonQuery() == 1;

    public List<EgressRow> ListAll()
    {
        var rows = new List<EgressRow>();
        using SqliteDataReader reader = _database.Use(_listAll).ExecuteReader();
        while (reader.Read())
        {
            rows.Add(Map(reader));
        }

        return rows;
    }

    public void Dispose()
    {
        _find.Dispose();
        _insert.Dispose();
        _close.Dispose();
        _lastSeq.Dispose();
        _listAll.Dispose();
    }

    private static int? Flag(bool? value) => value switch
    {
        true => 1,
        false => 0,
        null => null,
    };

    private static EgressRow Map(SqliteDataReader reader) => new(
        reader.GetId<OperationId>(0),
        reader.GetInt32(1),
        reader.GetEnum<EgressState>(2),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetDigest(5),
        reader.GetNullableDigest(6),
        reader.GetInt64(7),
        reader.GetNullableString(8),
        reader.IsDBNull(9) ? null : reader.GetInt32(9),
        reader.GetNullableDigest(10),
        reader.IsDBNull(11) ? null : reader.GetInt64(11),
        reader.IsDBNull(12) ? null : reader.GetInt32(12) != 0,
        reader.GetNullableString(13),
        reader.GetSeq(14),
        reader.GetNullableSeq(15));
}
