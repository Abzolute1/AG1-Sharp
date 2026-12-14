using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>
/// One SQLite connection to a journal with the settings of design spec §7.3.1, and the transaction that is
/// currently open on it. Not thread-safe: a connection belongs to exactly one task.
/// </summary>
internal sealed class JournalDatabase : IDisposable
{
    private const string Savepoint = "request";
    private const int SqliteCorrupt = 11;

    private JournalDatabase(SqliteConnection connection) => Connection = connection;

    public SqliteConnection Connection { get; }

    /// <summary>The open transaction, which every command must join.</summary>
    public SqliteTransaction? Transaction { get; private set; }

    /// <summary>Opens (creating if absent) the journal database for the single writer.</summary>
    public static JournalDatabase OpenForWrite(JournalPaths paths)
    {
        Directory.CreateDirectory(paths.Directory);
        JournalDatabase database = Open(paths.Database, SqliteOpenMode.ReadWriteCreate);
        try
        {
            using (var mode = new SqliteCommand("PRAGMA journal_mode = WAL;", database.Connection))
            {
                mode.ExecuteScalar();
            }

            using var settings = new SqliteCommand(
                "PRAGMA synchronous = FULL; PRAGMA wal_autocheckpoint = 1000;",
                database.Connection);
            settings.ExecuteNonQuery();
            return database;
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }

    /// <summary>Opens an existing journal database read-only.</summary>
    public static JournalDatabase OpenForRead(JournalPaths paths)
    {
        if (!File.Exists(paths.Database))
        {
            throw new JournalException(ErrorCodes.JournalUnreadable, $"There is no journal at '{paths.Directory}'.");
        }

        JournalDatabase database = Open(paths.Database, SqliteOpenMode.ReadOnly);
        try
        {
            using var settings = new SqliteCommand("PRAGMA query_only = ON;", database.Connection);
            settings.ExecuteNonQuery();
            return database;
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }

    /// <summary>Opens an empty private in-memory database with the journal's tables, for rebuilding projections.</summary>
    public static JournalDatabase OpenScratch()
    {
        JournalDatabase database = Open(":memory:", SqliteOpenMode.Memory);
        try
        {
            JournalSchema.CreateTables(database.Connection, transaction: null);
            return database;
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }

    /// <summary>Starts a write transaction (<c>BEGIN IMMEDIATE</c>).</summary>
    public void Begin() => Transaction = Connection.BeginTransaction(deferred: false);

    /// <summary>Starts a read transaction, so a multi-statement read sees one snapshot.</summary>
    public void BeginRead() => Transaction = Connection.BeginTransaction(deferred: true);

    public void Commit()
    {
        Transaction!.Commit();
        EndTransaction();
    }

    public void Rollback()
    {
        try
        {
            Transaction?.Rollback();
        }
        finally
        {
            EndTransaction();
        }
    }

    /// <summary>Marks the point one request can be undone to without undoing the requests before it.</summary>
    public void SaveRequest() => Transaction!.Save(Savepoint);

    public void RollbackRequest() => Transaction!.Rollback(Savepoint);

    public void ReleaseRequest() => Transaction!.Release(Savepoint);

    /// <summary>Attaches <paramref name="command"/> to the open transaction; every execution goes through this.</summary>
    public SqliteCommand Use(SqliteCommand command)
    {
        command.Transaction = Transaction;
        return command;
    }

    public int ReadApplicationId()
    {
        using var command = new SqliteCommand("PRAGMA application_id;", Connection, Transaction);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public int ReadUserVersion()
    {
        using var command = new SqliteCommand("PRAGMA user_version;", Connection, Transaction);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public bool HasAnyTable()
    {
        using var command = new SqliteCommand("SELECT count(*) FROM sqlite_master;", Connection, Transaction);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>Stamps an empty database as a journal.</summary>
    public void StampApplicationId()
    {
        using var command = new SqliteCommand("PRAGMA application_id = 1095184723;", Connection, Transaction);
        command.ExecuteNonQuery();
    }

    /// <summary>Records that the tables are those of <see cref="JournalSchema.Version"/>. The number is spelled out because a pragma takes no parameter.</summary>
    public void StampSchemaVersion()
    {
        using var command = new SqliteCommand(JournalSchema.UserVersionPragma, Connection, Transaction);
        command.ExecuteNonQuery();
        SetMeta(MetaKeys.SchemaVersion, JournalSchema.Version.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Runs <c>PRAGMA quick_check</c>; true when SQLite reports the file as sound.</summary>
    public bool QuickCheck() => QuickCheckProblem() is null;

    /// <summary>
    /// Runs <c>PRAGMA quick_check(3)</c>: null when SQLite reports the file as sound, else the first problems it names. A
    /// page so damaged that the check itself stops on it (<c>SQLITE_CORRUPT</c>) is a problem it names too.
    /// </summary>
    public string? QuickCheckProblem()
    {
        using var command = new SqliteCommand("PRAGMA quick_check(3);", Connection, Transaction);
        var problems = new List<string>();
        try
        {
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                problems.Add(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? string.Empty);
            }
        }
        catch (SqliteException error) when (error.SqliteErrorCode == SqliteCorrupt)
        {
            problems.Add($"{error.Message} ({SqliteFailure.Codes(error)})");
        }

        return problems is ["ok"] ? null : string.Join("; ", problems);
    }

    /// <summary>
    /// Whether the writer of <paramref name="epoch"/> ended it cleanly: its <c>epochs</c> row is <c>Closed</c>, which the
    /// writer sets in the same transaction as <c>journal.epoch_closed</c> (audit J2). Epoch 0 has no writer and no row, so
    /// it never counts as clean: a journal whose first recovery never committed is checked.
    /// </summary>
    public bool EpochEndedCleanly(int epoch)
    {
        using var command = new SqliteCommand("SELECT state FROM epochs WHERE epoch = $epoch;", Connection, Transaction);
        command.Parameters.AddWithValue("$epoch", epoch);
        return epoch > 0 && string.Equals(command.ExecuteScalar() as string, "Closed", StringComparison.Ordinal);
    }

    /// <summary>Writes a consistent copy of the whole database to the new file <paramref name="path"/> (<c>VACUUM INTO</c>); outside any transaction.</summary>
    public void CopyInto(string path)
    {
        using var command = new SqliteCommand("VACUUM INTO $path;", Connection);
        command.Parameters.AddWithValue("$path", path);
        command.ExecuteNonQuery();
    }

    /// <summary>Moves the whole WAL into the database file and empties it.</summary>
    public void Checkpoint()
    {
        using var command = new SqliteCommand("PRAGMA wal_checkpoint(TRUNCATE);", Connection);
        command.ExecuteNonQuery();
    }

    public string? GetMeta(string key)
    {
        using var command = new SqliteCommand("SELECT value FROM meta WHERE key = $key;", Connection, Transaction);
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    public void SetMeta(string key, string value)
    {
        using var command = new SqliteCommand(
            "INSERT INTO meta (key, value) VALUES ($key, $value) ON CONFLICT (key) DO UPDATE SET value = excluded.value;",
            Connection,
            Transaction);
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    /// <summary>Reads the journal head and current epoch from <c>meta</c>.</summary>
    public (Seq Seq, Sha256Digest Hash, Epoch Epoch) ReadHead()
    {
        long seq = long.Parse(RequireMeta(MetaKeys.HeadSeq), CultureInfo.InvariantCulture);
        Sha256Digest hash = Sha256Digest.Parse(RequireMeta(MetaKeys.HeadHash));
        int epoch = int.Parse(RequireMeta(MetaKeys.Epoch), CultureInfo.InvariantCulture);
        return (new Seq(seq), hash, new Epoch(epoch));
    }

    public string RequireMeta(string key) =>
        GetMeta(key) ?? throw new JournalException(ErrorCodes.NotAJournal, $"The journal has no '{key}' entry.");

    public void Dispose()
    {
        Transaction?.Dispose();
        Transaction = null;
        Connection.Dispose();
    }

    private static JournalDatabase Open(string dataSource, SqliteOpenMode mode)
    {
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dataSource,
            Mode = mode,
            Pooling = false,
            Cache = SqliteCacheMode.Private,

            // The library retries a busy database itself until a command's timeout, 30 s unless set: it is the same
            // 5 s as busy_timeout (§7.3.1), so a lock that is not released in time fails at the time the plan gives.
            DefaultTimeout = 5,
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();
            using var settings = new SqliteCommand(
                "PRAGMA foreign_keys = ON; PRAGMA trusted_schema = OFF; PRAGMA busy_timeout = 5000; PRAGMA cell_size_check = ON;",
                connection);
            settings.ExecuteNonQuery();
            return new JournalDatabase(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void EndTransaction()
    {
        Transaction?.Dispose();
        Transaction = null;
    }
}
