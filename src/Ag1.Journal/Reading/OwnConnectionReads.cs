using Ag1.Journal.Storage;

namespace Ag1.Journal.Reading;

/// <summary>
/// A read-only connection of the reader's own, for a process that holds no writer of the journal, such as
/// <c>ag1s-journal</c> (design spec P1.4 item 8, revision 11). Its queries are serialised.
/// </summary>
internal sealed class OwnConnectionReads : ReadPath
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JournalTables _tables;

    public OwnConnectionReads(JournalTables tables) => _tables = tables;

    /// <inheritdoc />
    public override async ValueTask<T> RunAsync<T>(Func<JournalTables, T> query, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Execute(_tables, query);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            JournalDatabase database = _tables.Database;
            _tables.Dispose();
            database.Dispose();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}
