namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// What a provider profile tells the context compiler (design spec §7.12.2). Every value has a default and
/// is clamped to the range the plan states when the budget is derived from it, so no profile can ask for a
/// working set the compiler was not designed for.
/// </summary>
/// <param name="WindowTokens">The model's context window in tokens.</param>
/// <param name="TargetRatio">The share of the window the working set aims at; default 0.62, used within 0.35 to 0.80.</param>
/// <param name="LowWaterRatio">The share of the target a rebase reduces to; default 0.78, used within 0.55 to 0.90.</param>
/// <param name="Cap">The most tokens the target may be whatever the window; null for the default of the window's size class. Never used below 8,192.</param>
/// <param name="Calibration">The factor a profile's measured token counts differ by from the estimate; 1 until a provider says otherwise (P5).</param>
public sealed record CompilerOptions(int WindowTokens, decimal TargetRatio = 0.62m, decimal LowWaterRatio = 0.78m, int? Cap = null, decimal Calibration = 1m);
