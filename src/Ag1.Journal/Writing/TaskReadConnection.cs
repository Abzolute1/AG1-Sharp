using Ag1.Journal.Reading;
using Ag1.Journal.Storage;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Writing;

/// <summary>
/// The journal task's read-only connection (design spec CO-6, P1.4 item 8, revision 11). The task opens it on the
/// first read and closes it before the writer closes, so the clean close still leaves no write-ahead log behind.
/// Not thread-safe by design: only the journal task uses it.
/// </summary>
internal sealed class TaskReadConnection
{
    private readonly JournalPaths _paths;
    private JournalTables? _tables;

    public TaskReadConnection(JournalPaths paths) => _paths = paths;

    /// <summary>Runs one read and answers it; a connection that cannot be opened fails only this read.</summary>
    public void Run(ReadRequest request)
    {
        JournalTables tables;
        try
        {
            tables = _tables ??= Open(_paths);
        }
        catch (Exception error) when (Refuse(request, error))
        {
            // The failure belongs to this read's caller; the journal task goes on and tries again on the next read.
            return;
        }

        request.Run(tables);
    }

    /// <summary>Closes the connection, if a read opened it; the journal task calls this as it ends.</summary>
    public void Close()
    {
        if (_tables is { } tables)
        {
            _tables = null;
            JournalDatabase database = tables.Database;
            tables.Dispose();
            database.Dispose();
        }
    }

    private static bool Refuse(ReadRequest request, Exception error)
    {
        request.Fail(error is SqliteException sqlite ? ReadPath.Unreadable(sqlite) : error);
        return true;
    }

    private static JournalTables Open(JournalPaths paths)
    {
        JournalDatabase database = JournalDatabase.OpenForRead(paths);
        try
        {
            return new JournalTables(database);
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }
}
