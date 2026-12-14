namespace Ag1.Fuzz;

/// <summary>Runs one seed through its target, bounded by <see cref="Limit"/> (AC-5.11: no hang beyond 1 s per seed).</summary>
public static class SeedRun
{
    /// <summary>The longest a seed may run.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    /// <summary>How <paramref name="seed"/> ended, and the exception it threw, if any.</summary>
    public static async Task<(SeedEnd End, Exception? Error)> RunAsync(FuzzTarget target, ReadOnlyMemory<byte> seed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);

        // On a pool thread, so that a target that never yields is bounded too.
        Task run = Task.Run(() => target.Run(seed), cancellationToken);
        try
        {
            await run.WaitAsync(Limit, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            return (SeedEnd.Returned, null);
        }
        catch (TimeoutException) when (!run.IsCompleted)
        {
            return (SeedEnd.Hung, null);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            return (target.Declared is { } declared && declared.IsInstanceOfType(error) ? SeedEnd.Declared : SeedEnd.Undeclared, error);
        }
    }
}
