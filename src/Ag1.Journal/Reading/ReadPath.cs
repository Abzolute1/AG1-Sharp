using Ag1.Domain.Errors;
using Ag1.Journal.Storage;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Reading;

/// <summary>
/// Where the queries of a <see cref="JournalReader"/> run (design spec P1.4 item 8, revision 11): on the journal
/// task of the writer the process holds (<see cref="JournalTaskReads"/>), or, in a process without a writer, on a
/// connection of the reader's own (<see cref="OwnConnectionReads"/>).
/// </summary>
internal abstract class ReadPath : IAsyncDisposable
{
    private protected ReadPath()
    {
    }

    /// <summary>Runs one query against the tables of a read-only connection and returns its answer.</summary>
    public abstract ValueTask<T> RunAsync<T>(Func<JournalTables, T> query, CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract ValueTask DisposeAsync();

    /// <summary>Runs a query on a connection; a SQLite failure becomes <see cref="ErrorCodes.JournalUnreadable"/>.</summary>
    public static T Execute<T>(JournalTables tables, Func<JournalTables, T> query)
    {
        try
        {
            return query(tables);
        }
        catch (SqliteException error)
        {
            throw Unreadable(error);
        }
    }

    /// <summary>The failure of a read that SQLite refused.</summary>
    public static JournalException Unreadable(SqliteException error) =>
        new(ErrorCodes.JournalUnreadable, $"The journal could not be read ({SqliteFailure.Codes(error)}).", error);
}
