using Ag1.Domain.Primitives;

namespace Ag1.Journal.Writing;

/// <summary>Record a blob file in the index.</summary>
internal sealed class BlobIndexRequest(Sha256Digest digest, long size) : WriterRequest
{
    public Sha256Digest Digest { get; } = digest;

    public long Size { get; } = size;

    public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override void Fail(Exception error) => Completion.TrySetException(error);
}
