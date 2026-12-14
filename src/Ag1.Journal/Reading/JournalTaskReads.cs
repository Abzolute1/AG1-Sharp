using Ag1.Journal.Storage;

namespace Ag1.Journal.Reading;

/// <summary>
/// Queries queued for the journal task of a writer, which runs each on its read-only connection after the write batch
/// it was taken with (design spec CO-6, P1.4 item 8, revision 11).
/// </summary>
internal sealed class JournalTaskReads : ReadPath
{
    private readonly JournalWriter _writer;

    public JournalTaskReads(JournalWriter writer) => _writer = writer;

    /// <inheritdoc />
    public override ValueTask<T> RunAsync<T>(Func<JournalTables, T> query, CancellationToken cancellationToken) =>
        _writer.ReadAsync(query, cancellationToken);

    /// <summary>Does nothing: the connection belongs to the journal task, which closes it when the writer closes.</summary>
    public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
