using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Events;

/// <summary>
/// The journal writer as everything in the Host sees it: after a batch has been committed, subscribers are told
/// that the journal has grown. They read the new events from the journal themselves, by sequence number.
/// </summary>
internal sealed class NotifyingJournalWriter(IJournalWriter inner, EventHub hub) : IJournalWriter
{
    public Epoch Epoch => inner.Epoch;

    public async ValueTask<AppendReceipt> AppendAsync(AppendBatch batch, CancellationToken cancellationToken)
    {
        AppendReceipt receipt = await inner.AppendAsync(batch, cancellationToken).ConfigureAwait(false);
        hub.Advance(receipt.LastSeq.Value);
        return receipt;
    }

    /// <summary>Does nothing: the Host owns the writer underneath and disposes it last.</summary>
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
