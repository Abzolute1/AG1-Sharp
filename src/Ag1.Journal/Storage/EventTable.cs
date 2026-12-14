using System.Globalization;
using Ag1.Domain.Primitives;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and appends rows of the <c>events</c> table, the append-only log.</summary>
internal sealed class EventTable : IDisposable
{
    internal const string Columns = "seq, event_id, epoch, stream_id, stream_seq, type, schema_ver, occurred_utc, causation_id, correlation_id, payload, payload_sha256, prev_hash, hash";

    private readonly JournalDatabase _database;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _streamVersion;
    private readonly SqliteCommand _read;
    private readonly SqliteCommand _readStream;
    private readonly SqliteCommand _lastOfType;
    private readonly SqliteCommand _count;

    public EventTable(JournalDatabase database)
    {
        _database = database;
        _insert = new SqliteCommand(
            "INSERT INTO events (" + Columns + ") VALUES ($seq, $id, $epoch, $stream, $streamSeq, $type, $schema, $occurred, $causation, $correlation, $payload, $payloadHash, $prev, $hash);",
            database.Connection).Declare("$seq", "$id", "$epoch", "$stream", "$streamSeq", "$type", "$schema", "$occurred", "$causation", "$correlation", "$payload", "$payloadHash", "$prev", "$hash");
        _streamVersion = new SqliteCommand("SELECT coalesce(max(stream_seq), 0) FROM events WHERE stream_id = $stream;", database.Connection).Declare("$stream");
        _read = new SqliteCommand("SELECT " + Columns + " FROM events WHERE seq >= $from ORDER BY seq LIMIT $max;", database.Connection).Declare("$from", "$max");
        _readStream = new SqliteCommand(
            "SELECT " + Columns + " FROM events WHERE stream_id = $stream AND stream_seq > $after ORDER BY stream_seq LIMIT $max;",
            database.Connection).Declare("$stream", "$after", "$max");
        _lastOfType = new SqliteCommand("SELECT coalesce(max(seq), 0) FROM events WHERE type = $type;", database.Connection).Declare("$type");
        _count = new SqliteCommand("SELECT count(*) FROM events;", database.Connection);
    }

    public void Insert(StoredEvent row) =>
        _database.Use(_insert)
            .Bind("$seq", row.Seq)
            .Bind("$id", row.Id)
            .Bind("$epoch", row.Epoch)
            .Bind("$stream", row.Stream)
            .Bind("$streamSeq", row.StreamSeq)
            .Bind("$type", row.Type)
            .Bind("$schema", row.SchemaVersion)
            .Bind("$occurred", row.OccurredUtc)
            .Bind("$causation", row.CausationId)
            .Bind("$correlation", row.CorrelationId)
            .Bind("$payload", row.Payload)
            .Bind("$payloadHash", row.PayloadSha256)
            .Bind("$prev", row.PrevHash)
            .Bind("$hash", row.Hash)
            .ExecuteNonQuery();

    /// <summary>The number of events in the stream, which is the <c>stream_seq</c> of its last event.</summary>
    public long StreamVersion(StreamId stream) =>
        Convert.ToInt64(_database.Use(_streamVersion).Bind("$stream", stream.Value).ExecuteScalar(), CultureInfo.InvariantCulture);

    public List<StoredEvent> Read(long fromSeq, int maxCount) =>
        ReadAll(_database.Use(_read).Bind("$from", fromSeq).Bind("$max", maxCount));

    public List<StoredEvent> ReadStream(StreamId stream, long afterStreamSeq, int maxCount) =>
        ReadAll(_database.Use(_readStream).Bind("$stream", stream.Value).Bind("$after", afterStreamSeq).Bind("$max", maxCount));

    /// <summary>The sequence number of the last event of this type, or 0 when there is none.</summary>
    public long LastSeqOfType(string type) =>
        Convert.ToInt64(_database.Use(_lastOfType).Bind("$type", type).ExecuteScalar(), CultureInfo.InvariantCulture);

    public long Count() => Convert.ToInt64(_database.Use(_count).ExecuteScalar(), CultureInfo.InvariantCulture);

    public void Dispose()
    {
        _insert.Dispose();
        _streamVersion.Dispose();
        _read.Dispose();
        _readStream.Dispose();
        _lastOfType.Dispose();
        _count.Dispose();
    }

    internal static List<StoredEvent> ReadAll(SqliteCommand command)
    {
        var rows = new List<StoredEvent>();
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new StoredEvent(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetInt64(4),
                reader.GetString(5),
                reader.GetInt32(6),
                reader.GetString(7),
                reader.GetNullableString(8),
                reader.GetNullableString(9),
                reader.GetFieldValue<byte[]>(10),
                reader.GetFieldValue<byte[]>(11),
                reader.GetFieldValue<byte[]>(12),
                reader.GetFieldValue<byte[]>(13)));
        }

        return rows;
    }
}
