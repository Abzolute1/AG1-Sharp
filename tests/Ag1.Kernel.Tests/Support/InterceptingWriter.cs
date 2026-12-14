using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Tests.Support;

/// <summary>A journal writer that lets a test act right after a batch has been committed.</summary>
internal sealed class InterceptingWriter(IJournalWriter inner, Func<AppendBatch, Task> afterAppend) : IJournalWriter
{
    public Epoch Epoch => inner.Epoch;

    public async ValueTask<AppendReceipt> AppendAsync(AppendBatch batch, CancellationToken cancellationToken)
    {
        AppendReceipt receipt = await inner.AppendAsync(batch, cancellationToken);
        await afterAppend(batch);
        return receipt;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
