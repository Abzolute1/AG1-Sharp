using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>
/// The single writer of the journal (design spec CO-1, §7.3.2). Exactly one exists per journal; it holds the
/// epoch it opened with and can never append once a later epoch exists.
/// </summary>
public interface IJournalWriter : IAsyncDisposable
{
    /// <summary>The epoch this writer opened.</summary>
    Epoch Epoch { get; }

    /// <summary>
    /// Appends a batch atomically. Completes only after the batch is durable. Fails with a
    /// <see cref="Errors.JournalException"/> or <see cref="Errors.AuthorityException"/> naming the violated rule;
    /// a domain failure affects only this batch, a fencing or storage failure faults the writer for good.
    /// </summary>
    ValueTask<AppendReceipt> AppendAsync(AppendBatch batch, CancellationToken cancellationToken);
}
