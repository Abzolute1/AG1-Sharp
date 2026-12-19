using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The calls the guard watches, between their proposal and their outcome (plan revision 47, R11): the call being run
/// names its key before it is proposed, and the operation proposed for it under its tool's name carries it.
/// </summary>
internal sealed class GuardWatch
{
    private readonly Dictionary<OperationId, GuardKey> _operations = [];
    private GuardKey? _expected;

    /// <summary>The next operation proposed under <paramref name="key"/>'s tool is the watched call.</summary>
    public void Expect(GuardKey key) => _expected = key;

    /// <summary>A test failure in the same batch as the ordinary observation.</summary>
    public GuardObserved? Failure(OperationId id, Contracts.Tools.ToolReceipt receipt) =>
        _operations.TryGetValue(id, out GuardKey? key) ? TestRetry.Failure(key, receipt) : null;

    /// <summary>The call has been run; an operation not yet proposed for it will not be.</summary>
    public void Forget() => _expected = null;

    /// <summary>
    /// <paramref name="batch"/> with the guard's events (R11): after a watched call's <c>op.succeeded</c> or
    /// <c>op.failed</c>, <c>guard.observed</c> with its result; after a successful change of a target that existed,
    /// <c>guard.cleared</c> of its revision before the change. A watched call cancelled or interrupted is forgotten.
    /// </summary>
    /// <remarks>
    /// The watch changes only through <paramref name="appended"/>, called once the batch is in the journal, so a batch
    /// offered again after a conflict is augmented from the same watch.
    /// </remarks>
    public EventPayload[] Augment(EventPayload[] batch, out Action appended)
    {
        appended = static () => { };
        if (_expected is null && _operations.Count == 0)
        {
            return batch;
        }

        var operations = new Dictionary<OperationId, GuardKey>(_operations);
        GuardKey? expected = _expected;
        var output = new List<EventPayload>(batch.Length + 2);
        foreach (EventPayload payload in batch)
        {
            output.Add(payload);
            switch (payload)
            {
                case OpProposed proposed when expected is { } key && string.Equals(proposed.Kind, key.Tool, StringComparison.Ordinal):
                    operations[proposed.OperationId] = key;
                    expected = null;
                    break;
                case OpSucceeded succeeded when operations.Remove(succeeded.OperationId, out GuardKey? key):
                    output.Add(new GuardObserved(key.Tool, key.Args, succeeded.ResultDigest, key.Target));
                    if (key.Tool is "write" or "edit" && key.IsFile)
                    {
                        output.Add(new GuardCleared(key.Target));
                    }

                    break;
                case OpFailed failed when operations.Remove(failed.OperationId, out GuardKey? key):
                    output.Add(new GuardObserved(key.Tool, key.Args, failed.ResultDigest, key.Target));
                    break;
                case OpCancelled cancelled:
                    operations.Remove(cancelled.OperationId);
                    break;
                case OpInterrupted interrupted:
                    operations.Remove(interrupted.OperationId);
                    break;
                case OpDenied denied:
                    operations.Remove(denied.OperationId);
                    break;
            }
        }

        appended = () =>
        {
            _operations.Clear();
            foreach ((OperationId id, GuardKey key) in operations)
            {
                _operations[id] = key;
            }

            _expected = expected;
        };
        return output.Count == batch.Length ? batch : [.. output];
    }
}
