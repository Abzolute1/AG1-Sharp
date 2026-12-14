using Ag1.Domain.Ports;

namespace Ag1.Journal.Writing;

/// <summary>Append a batch.</summary>
internal sealed class AppendRequest(AppendBatch batch) : WriterRequest
{
    public AppendBatch Batch { get; } = batch;

    public TaskCompletionSource<AppendReceipt> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override void Fail(Exception error) => Completion.TrySetException(error);
}
