namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// Waits for a held tool call to start while its turn runs. A turn that ends first, because the call was refused or never sent, fails
/// the test at once with how the turn ended, rather than leaving it waiting for a call that never comes until the run's own limit.
/// </summary>
internal static class CallStarted
{
    public static async Task WaitAsync<T>(TaskCompletionSource running, Task<T> turn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(running);
        ArgumentNullException.ThrowIfNull(turn);
        Task first = await Task.WhenAny(running.Task, turn).WaitAsync(cancellationToken);
        if (!ReferenceEquals(first, running.Task))
        {
            if (turn.IsCompletedSuccessfully)
            {
                Assert.Fail("The turn ended before the held call started, with " + await turn);
            }

            Assert.Fail("The turn ended before the held call started: " + (turn.Exception?.GetBaseException().Message ?? turn.Status.ToString()));
        }
    }
}
