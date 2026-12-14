using Ag1.Domain.Primitives;

namespace Ag1.Journal;

/// <summary>
/// The files of one journal directory (design spec §7.3.1): <c>journal.db</c> with its WAL, <c>journal.lock</c>,
/// <c>blobs\&lt;aa&gt;\&lt;rest&gt;</c>, <c>staging\</c> and <c>backups\</c>.
/// </summary>
public sealed class JournalPaths
{
    /// <summary>Names the files under <paramref name="directory"/>.</summary>
    public JournalPaths(string directory)
    {
        Directory = Path.GetFullPath(directory);
        Database = Path.Combine(Directory, "journal.db");
        Lock = Path.Combine(Directory, "journal.lock");
        Blobs = Path.Combine(Directory, "blobs");
        Staging = Path.Combine(Directory, "staging");
        Backups = Path.Combine(Directory, "backups");
    }

    /// <summary>Names the files under <paramref name="directory"/>, with the database at <paramref name="database"/> instead: salvage verifies the file it built, beside the journal's blobs, before it puts it in place.</summary>
    internal JournalPaths(string directory, string database)
        : this(directory) => Database = Path.GetFullPath(database);

    /// <summary>The journal directory.</summary>
    public string Directory { get; }

    /// <summary>The SQLite database.</summary>
    public string Database { get; }

    /// <summary>The file a writer holds open exclusively for its whole lifetime.</summary>
    public string Lock { get; }

    /// <summary>The root of the content-addressed blob files.</summary>
    public string Blobs { get; }

    /// <summary>Where a blob is written before it is renamed into place.</summary>
    public string Staging { get; }

    /// <summary>
    /// Where a writer keeps the copy of the database it takes before it upgrades the schema (audit J9), and where
    /// <c>ag1s-journal salvage</c> keeps the damaged file it replaced. See <c>JournalBackups</c> for names and how many are kept.
    /// </summary>
    public string Backups { get; }

    /// <summary>The file that holds the blob with this digest: <c>blobs\&lt;first two hex&gt;\&lt;remaining 62&gt;</c>.</summary>
    public string BlobFile(Sha256Digest digest)
    {
        string hex = digest.ToString()["sha256:".Length..];
        return Path.Combine(Blobs, hex[..2], hex[2..]);
    }
}
