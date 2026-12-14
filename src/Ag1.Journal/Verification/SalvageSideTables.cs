using System.Security.Cryptography;
using Ag1.Domain.Primitives;
using Ag1.Journal.Storage;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Verification;

/// <summary>
/// The two tables of a journal that no event implies, copied by salvage (audit J1): the blob index, a row for each blob
/// whose file is still there and still holds its digest's bytes (read from the damaged index, or, when that cannot be read,
/// from the blob files themselves), and the vault's stored values as they were.
/// </summary>
internal static class SalvageSideTables
{
    private const int FirstVaultVersion = 8;

    /// <summary>Copies both tables into <paramref name="target"/>, inside its open transaction.</summary>
    public static Copied Copy(JournalDatabase damaged, JournalDatabase target, JournalPaths paths, DateTimeOffset now, CancellationToken cancellationToken)
    {
        (int indexed, int lost) = CopyBlobs(damaged, target, paths, now, cancellationToken);
        (int kept, bool secretsLost) = CopySecrets(damaged, target);
        return new Copied(indexed, lost, kept, secretsLost);
    }

    private static (int Indexed, int Lost) CopyBlobs(JournalDatabase damaged, JournalDatabase target, JournalPaths paths, DateTimeOffset now, CancellationToken cancellationToken)
    {
        List<(Sha256Digest Digest, long Size, string Stored)> rows = ReadBlobIndex(damaged) ?? ScanBlobFiles(paths, now);
        int indexed = 0;
        using var insert = new SqliteCommand("INSERT OR IGNORE INTO blobs (sha256, size, stored_utc) VALUES ($digest, $size, $stored);", target.Connection, target.Transaction);
        foreach ((Sha256Digest digest, long size, string stored) in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Holds(paths.BlobFile(digest), digest, size))
            {
                continue;
            }

            insert.Parameters.Clear();
            insert.Parameters.AddWithValue("$digest", digest.ToArray());
            insert.Parameters.AddWithValue("$size", size);
            insert.Parameters.AddWithValue("$stored", stored);
            insert.ExecuteNonQuery();
            indexed++;
        }

        return (indexed, rows.Count - indexed);
    }

    private static (int Kept, bool Lost) CopySecrets(JournalDatabase damaged, JournalDatabase target)
    {
        var rows = new List<(string Kind, string Name, byte[] Ciphertext, string Updated)>();
        try
        {
            if (damaged.ReadUserVersion() < FirstVaultVersion)
            {
                return (0, false);
            }

            using var read = new SqliteCommand("SELECT kind, name, ciphertext, updated_utc FROM secrets ORDER BY kind, name;", damaged.Connection);
            using SqliteDataReader reader = read.ExecuteReader();
            while (reader.Read())
            {
                rows.Add((reader.GetString(0), reader.GetString(1), reader.GetFieldValue<byte[]>(2), reader.GetString(3)));
            }
        }
        catch (SqliteException)
        {
            return (0, true);
        }

        using var insert = new SqliteCommand("INSERT INTO secrets (kind, name, ciphertext, updated_utc) VALUES ($kind, $name, $ciphertext, $updated);", target.Connection, target.Transaction);
        foreach ((string kind, string name, byte[] ciphertext, string updated) in rows)
        {
            insert.Parameters.Clear();
            insert.Parameters.AddWithValue("$kind", kind);
            insert.Parameters.AddWithValue("$name", name);
            insert.Parameters.AddWithValue("$ciphertext", ciphertext);
            insert.Parameters.AddWithValue("$updated", updated);
            insert.ExecuteNonQuery();
        }

        return (rows.Count, false);
    }

    private static List<(Sha256Digest Digest, long Size, string Stored)>? ReadBlobIndex(JournalDatabase damaged)
    {
        try
        {
            var rows = new List<(Sha256Digest, long, string)>();
            using var read = new SqliteCommand("SELECT sha256, size, stored_utc FROM blobs ORDER BY sha256;", damaged.Connection);
            using SqliteDataReader reader = read.ExecuteReader();
            while (reader.Read())
            {
                byte[] digest = reader.GetFieldValue<byte[]>(0);
                if (digest.Length == Sha256Digest.ByteLength)
                {
                    rows.Add((new Sha256Digest(digest), reader.GetInt64(1), reader.GetString(2)));
                }
            }

            return rows;
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary>Every file under <c>blobs</c> named as a digest, as the index would hold it; the time is the salvage's.</summary>
    private static List<(Sha256Digest Digest, long Size, string Stored)> ScanBlobFiles(JournalPaths paths, DateTimeOffset now)
    {
        var rows = new List<(Sha256Digest, long, string)>();
        if (!Directory.Exists(paths.Blobs))
        {
            return rows;
        }

        foreach (string file in Directory.EnumerateFiles(paths.Blobs, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(Path.GetDirectoryName(file)!) + Path.GetFileName(file);
            if (Sha256Digest.TryParse("sha256:" + name, out Sha256Digest digest) && string.Equals(paths.BlobFile(digest), file, StringComparison.OrdinalIgnoreCase))
            {
                rows.Add((digest, new FileInfo(file).Length, UtcTimestamp.ToText(now)));
            }
        }

        return rows;
    }

    private static bool Holds(string path, Sha256Digest digest, long size)
    {
        try
        {
            using FileStream file = File.OpenRead(path);
            return file.Length == size && new Sha256Digest(SHA256.HashData(file)) == digest;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What was copied.</summary>
    public sealed record Copied(int BlobsIndexed, int BlobsLost, int SecretsKept, bool SecretsLost);
}
