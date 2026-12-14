using Ag1.Domain.Recovery;

namespace Ag1.Journal.Writing;

/// <summary>
/// Open the next epoch of a writer whose storage failed (audit J4). The journal task runs it after every request queued
/// before it; the answer is what the new epoch's recovery made terminal.
/// </summary>
internal sealed class ReopenRequest : WriterRequest
{
    public TaskCompletionSource<RecoveryCounts> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override void Fail(Exception error) => Completion.TrySetException(error);
}
