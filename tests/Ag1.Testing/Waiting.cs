namespace Ag1.Testing;

/// <summary>Waiting for an event instead of for time to pass (design spec §9.0: no test sleeps on the wall clock).</summary>
public static class Waiting
{
    /// <summary>Completes, as cancelled, when <paramref name="cancellationToken"/> is cancelled, and not before.</summary>
    public static async Task UntilCancelledAsync(CancellationToken cancellationToken)
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (cancellationToken.Register(() => cancelled.TrySetCanceled(cancellationToken)))
        {
            await cancelled.Task;
        }
    }
}
