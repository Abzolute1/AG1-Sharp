using Ag1.Domain.Primitives;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context;

/// <summary>
/// The budget and configuration key a session's next compile is under (design spec P5.4 contract 10; plan revision
/// 65, design notes C1 to C3). A session that calibrates compiles under the factor in force.
/// It takes the moving average instead when that has drifted by more than 10 %, and when the key changes for another
/// reason, which is contract 10's "next rebase": that compile is canonical anyway.
/// </summary>
internal static class Calibration
{
    /// <summary>The budget and key of the next compile, and the factor in ten-thousandths when it changes; null when not.</summary>
    /// <exception cref="ArgumentException">The session calibrates and the options name a calibration factor of their own.</exception>
    public static (ContextBudget Budget, Sha256Digest Key, int? Changed) Choose(KernelOptions options, Sha256Digest toolSurface, SessionRecord record)
    {
        if (!options.CalibrateTokens)
        {
            return Under(options, toolSurface, options.Context.Calibration, changed: false);
        }

        if (options.Context.Calibration != 1m)
        {
            throw new ArgumentException("A session that calibrates its token estimates takes no calibration factor from its options.", nameof(options));
        }

        CalibrationRecord calibration = record.Calibration;
        (ContextBudget Budget, Sha256Digest Key, int? Changed) current = Under(options, toolSurface, calibration.Effective, changed: false);
        bool rekeyed = record.ContextKey is { } known && known != current.Key;
        return (calibration.Drifted || rekeyed) && calibration.Taken != calibration.Effective
            ? Under(options, toolSurface, calibration.Taken, changed: true)
            : current;
    }

    private static (ContextBudget Budget, Sha256Digest Key, int? Changed) Under(KernelOptions options, Sha256Digest toolSurface, decimal factor, bool changed)
    {
        ContextBudget budget = Budget(options, factor);
        return (budget, ConfigurationKey.Compute(options, budget, toolSurface), changed ? (int)(factor * 10_000m) : null);
    }

    /// <summary>Use the same wire allowances for a newly requested artifact page and the compile that will receive it.</summary>
    internal static ContextBudget Budget(KernelOptions options, decimal factor)
    {
        ContextBudget budget = ContextBudget.From(options.Context with { Calibration = factor }, Compiler.WorkingMemory.FloorOf(options.MaxOutputTokens));
        // Only measured small windows need a cold-start allowance for dense local output.
        // Keep this independent of whether the selected wire replays earlier state messages.
        if (options.CalibrateTokens && options.Provider.SelfHosted
            && options.Context.WindowTokens < Ag1.Domain.Providers.ProviderProfile.KeepsStatesFromWindow)
        {
            budget = budget with { SmallLocalWindow = true };
        }

        return budget;
    }
}
