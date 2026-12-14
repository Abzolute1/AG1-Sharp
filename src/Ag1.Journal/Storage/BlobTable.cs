using Ag1.Domain.Primitives;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>Reads and writes the <c>blobs</c> index of content-addressed files.</summary>
internal sealed class BlobTable : IDisposable
{
    private readonly JournalDatabase _database;
    private readonly SqliteCommand _insert;
    private readonly SqliteCommand _find;
    private readonly SqliteCommand _listAll;

    public BlobTable(JournalDatabase database)
    {
        _database = database;
        _insert = new SqliteCommand(
            "INSERT OR IGNORE INTO blobs (sha256, size, stored_utc) VALUES ($digest, $size, $stored);",
            database.Connection).Declare("$digest", "$size", "$stored");
        _find = new SqliteCommand("SELECT size FROM blobs WHERE sha256 = $digest;", database.Connection).Declare("$digest");
        _listAll = new SqliteCommand("SELECT sha256, size FROM blobs ORDER BY sha256;", database.Connection);
    }

    /// <summary>Indexes a blob; indexing one that is already indexed changes nothing.</summary>
    public void Index(Sha256Digest digest, long size, DateTimeOffset storedUtc) =>
        _database.Use(_insert).Bind("$digest", digest).Bind("$size", size).Bind("$stored", storedUtc).ExecuteNonQuery();

    /// <summary>The indexed size of the blob, or null when it is not indexed.</summary>
    public long? FindSize(Sha256Digest digest) =>
        _database.Use(_find).Bind("$digest", digest).ExecuteScalar() is long size ? size : null;

    public List<(Sha256Digest Digest, long Size)> ListAll()
    {
        var rows = new List<(Sha256Digest, long)>();
        using SqliteDataReader reader = _database.Use(_listAll).ExecuteReader();
        while (reader.Read())
        {
            rows.Add((reader.GetDigest(0), reader.GetInt64(1)));
        }

        return rows;
    }

    public void Dispose()
    {
        _insert.Dispose();
        _find.Dispose();
        _listAll.Dispose();
    }
}
