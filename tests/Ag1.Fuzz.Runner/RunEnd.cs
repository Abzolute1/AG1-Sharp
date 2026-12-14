using System.Runtime.ExceptionServices;

namespace Ag1.Fuzz;

/// <summary>
/// How <c>ag1s-fuzz</c> starts a target on one input and judges its end (plan revision 69,
/// design notes C4). It uses no fuzzing package, so <c>Ag1.Fuzz</c>'s tests link it as well.
/// Nothing here waits: AG1006 lets only <c>Main</c> block, and the driver's callback is a lambda.
/// </summary>
public static class RunEnd
{
    /// <summary>
    /// Starts one run. A target that is not an async method throws at the call itself (canonical JSON does), so what it
    /// throws then is its task's fault, judged as every other end is.
    /// </summary>
    public static Task Start(FuzzTarget target, byte[] input)
    {
        ArgumentNullException.ThrowIfNull(target);
        try
        {
            return target.Run(input);
        }
        catch (Exception thrown) when (thrown is not OutOfMemoryException)
        {
            return Task.FromException(thrown);
        }
    }

    /// <summary>
    /// The end of one run. Every target reads its input from memory, through readers whose reads complete at once, so its
    /// task has ended when it returns; one that has not is itself a finding, never waited for. A fault of the target's
    /// declared type is an expected end; any other fault leaves with its own exception, which the driver records as a
    /// crash.
    /// </summary>
    /// <exception cref="InvalidOperationException">The task had not ended.</exception>
    /// <exception cref="OperationCanceledException">The task was cancelled.</exception>
    public static void Settle(FuzzTarget target, Task run)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(run);
        if (!run.IsCompleted)
        {
            throw new InvalidOperationException($"The target '{target.Name}' did not finish when it returned; the runner does not wait for it.");
        }

        if (run.IsCanceled)
        {
            throw new OperationCanceledException($"The target '{target.Name}' was cancelled.");
        }

        if (run.Exception?.InnerException is { } error && !(target.Declared is { } declared && declared.IsInstanceOfType(error)))
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
