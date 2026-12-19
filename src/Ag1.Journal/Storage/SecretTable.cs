using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Secrets;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>
/// The <c>secrets</c> table of journal schema 8 (plan revision 90, C35): a large secret's DPAPI ciphertext by kind and name.
/// It is the vault's own store, written directly as the blob index is, and is no projection of events: a delete removes
/// its row, which no event could do. The events say only that a secret was set or deleted.
/// </summary>
internal sealed class SecretTable : IDisposable
{
    private readonly JournalDatabase _database;
    private readonly SqliteCommand _put;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _delete;

    public SecretTable(JournalDatabase database)
    {
        _database = database;
        _put = new SqliteCommand(
            "INSERT INTO secrets (kind, name, ciphertext, updated_utc) VALUES ($kind, $name, $cipher, $updated) "
            + "ON CONFLICT (kind, name) DO UPDATE SET ciphertext = excluded.ciphertext, updated_utc = excluded.updated_utc;",
            database.Connection).Declare("$kind", "$name", "$cipher", "$updated");
        _find = new SqliteCommand("SELECT ciphertext FROM secrets WHERE kind = $kind AND name = $name;", database.Connection).Declare("$kind", "$name");
        _delete = new SqliteCommand("DELETE FROM secrets WHERE kind = $kind AND name = $name;", database.Connection).Declare("$kind", "$name");
    }

    /// <summary>Keeps <paramref name="ciphertext"/>, replacing any; true when a row was there before.</summary>
    public bool Put(string kind, string name, byte[] ciphertext, DateTimeOffset updatedUtc)
    {
        bool existed = Find(kind, name) is not null;
        _database.Use(_put).Bind("$kind", kind).Bind("$name", name).Bind("$cipher", ciphertext).Bind("$updated", updatedUtc).ExecuteNonQuery();
        return existed;
    }

    public byte[]? Find(string kind, string name) =>
        _database.Use(_find).Bind("$kind", kind).Bind("$name", name).ExecuteScalar() as byte[];

    public bool Delete(string kind, string name) =>
        _database.Use(_delete).Bind("$kind", kind).Bind("$name", name).ExecuteNonQuery() > 0;

    /// <summary>Reads only the latest vault change on the journal stream. Epoch and recovery events may follow it.</summary>
    public static SecretChange? LastChange(JournalTables tables)
    {
        long sequence = Math.Max(
            tables.Streams.LastOfType(StreamId.Journal, EventTypes.SecretSet, long.MaxValue),
            tables.Streams.LastOfType(StreamId.Journal, EventTypes.SecretDeleted, long.MaxValue));
        if (sequence == 0)
        {
            return null;
        }

        StoredEvent row = tables.Events.Read(sequence, 1).Single();
        EventId id = EventId.Parse(row.Id);
        return EventRegistry.Decode(row.Type, row.SchemaVersion, row.Payload) switch
        {
            SecretSet set => new SecretChange(id, set.Kind, set.Name, set.Fingerprint),
            SecretDeleted deleted => new SecretChange(id, deleted.Kind, deleted.Name, null),
            _ => throw new JournalException(ErrorCodes.BatchInvalid, "The vault event could not be identified."),
        };
    }

    public void Dispose()
    {
        _put.Dispose();
        _find.Dispose();
        _delete.Dispose();
    }
}
