using System.Globalization;
using System.Security.Cryptography;
using Ag1.Journal;
using Ag1.Testing.Manifest;
using Microsoft.Data.Sqlite;

namespace Ag1.Testing.Journals;

/// <summary>
/// What AC-1.15's "byte-identical" compares (design spec revision 12, row S-P1-45, blocker B-P4-02): the database
/// with its write-ahead log folded in, and every file of the blob tree, byte for byte. The fold is done on a copy, in
/// a directory of the test's own, so the journal itself is not touched. The <c>-shm</c> index and the lock file are
/// not compared: SQLite rebuilds the one, and the other names the process that holds it.
/// </summary>
public sealed class CommittedImage : IEquatable<CommittedImage>
{
    private readonly byte[] _database;
    private readonly SortedDictionary<string, byte[]> _blobs;

    private CommittedImage(byte[] database, SortedDictionary<string, byte[]> blobs)
    {
        _database = database;
        _blobs = blobs;
    }

    /// <summary>How many files the blob tree holds.</summary>
    public int BlobFileCount => _blobs.Count;

    /// <summary>Takes the image of a journal as it is now on disk; a writer may hold it, or nobody.</summary>
    public static CommittedImage Take(JournalPaths paths)
    {
        var blobs = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        if (Directory.Exists(paths.Blobs))
        {
            foreach (string file in Directory.EnumerateFiles(paths.Blobs, "*", SearchOption.AllDirectories))
            {
                blobs.Add(Path.GetRelativePath(paths.Blobs, file), ReadShared(file));
            }
        }

        return new CommittedImage(FoldedDatabase(paths), blobs);
    }

    /// <summary>Whether the blob trees of the two images are the same files with the same bytes.</summary>
    public bool HasSameBlobsAs(CommittedImage other) =>
        _blobs.Keys.SequenceEqual(other._blobs.Keys, StringComparer.Ordinal)
        && _blobs.All(entry => entry.Value.AsSpan().SequenceEqual(other._blobs[entry.Key]));

    /// <inheritdoc />
    public bool Equals(CommittedImage? other) =>
        other is not null && _database.AsSpan().SequenceEqual(other._database) && HasSameBlobsAs(other);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as CommittedImage);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_database.Length, _blobs.Count);

    /// <summary>The sizes and digests, which is what an assertion failure shows.</summary>
    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"database {_database.Length} bytes {Digest(_database)}; blob tree: {string.Join(", ", _blobs.Select(static entry => $"{entry.Key} {Digest(entry.Value)}"))}");

    /// <summary>Copies the database and its log, checkpoints the copy and returns the copy's database file.</summary>
    private static byte[] FoldedDatabase(JournalPaths paths)
    {
        string copy = TestManifest.CreateFolder("ag1s-image-");
        try
        {
            string database = Path.Combine(copy, Path.GetFileName(paths.Database));
            File.WriteAllBytes(database, ReadShared(paths.Database));
            string log = paths.Database + "-wal";
            if (File.Exists(log))
            {
                File.WriteAllBytes(database + "-wal", ReadShared(log));
            }

            string connectionString = new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString();
            using (var connection = new SqliteConnection(connectionString))
            {
                connection.Open();
                using var checkpoint = new SqliteCommand("PRAGMA wal_checkpoint(TRUNCATE);", connection);
                checkpoint.ExecuteNonQuery();
            }

            return File.ReadAllBytes(database);
        }
        finally
        {
            TestManifest.DeleteFolder(copy);
        }
    }

    /// <summary>Reads a file that a writer may still hold open.</summary>
    private static byte[] ReadShared(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];
}
