namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// The budget values of one compile (design spec §7.12.2), derived from the options by whole-number and
/// decimal arithmetic only, so that the same options give the same values on every machine.
/// </summary>
/// <param name="Target">The working target <c>T</c>: what the fixed cost and the history together aim to stay within.</param>
/// <param name="LowWater">The low-water mark <c>L</c>: what a rebase reduces to, so that the next requests have room.</param>
/// <param name="LeaseBudget">The most tokens leased tool results and their calls may keep protected.</param>
/// <param name="StubBudget">The most tokens the stubs resident in a projection may take before the oldest are evicted.</param>
/// <param name="StubLowWater">What eviction reduces the resident stubs to.</param>
/// <param name="Calibration">The factor applied to every token estimate.</param>
public sealed record ContextBudget(int Target, int LowWater, int LeaseBudget, int StubBudget, int StubLowWater, decimal Calibration)
{
    /// <summary>Account for dense numeric tool output before local calibration has seen that type of text.</summary>
    internal bool ReserveDenseDigits { get; init; }

    /// <summary>A window of at least this many tokens gets the large cap.</summary>
    public const int LargeWindowTokens = 200_000;

    /// <summary>The cap of the target for a large window.</summary>
    public const int LargeCap = 160_000;

    /// <summary>The cap of the target for every other window.</summary>
    public const int SmallCap = 48_000;

    /// <summary>No cap is ever used below this.</summary>
    public const int MinCap = 8_192;

    /// <summary>The most tokens stubs may take, whatever the target.</summary>
    public const int MaxStubBudget = 8_000;

    /// <summary>The stub budget is never below this.</summary>
    public const int MinStubBudget = 512;

    /// <summary>The most messages one compile takes; more is a capacity error, never a silent cut.</summary>
    public const int MaxMessages = 100_000;

    /// <summary>The most bytes one compile takes.</summary>
    public const long MaxBytes = 128L * 1024 * 1024;

    /// <summary>The range the target's share of the window is used within.</summary>
    public const decimal MinTargetRatio = 0.35m, MaxTargetRatio = 0.80m;

    /// <summary>The range the low water's share of the target is used within.</summary>
    public const decimal MinLowWaterRatio = 0.55m, MaxLowWaterRatio = 0.90m;

    private const decimal LeaseShare = 0.10m;
    private const decimal StubShare = 0.18m;
    private const decimal StubLowWaterShare = 0.70m;
    /// <summary>The UTF-16 units one estimated token stands for.</summary>
    public const int UnitsPerToken = 3;

    /// <summary>The most tokens the margin between a request's estimate and the window ever is.</summary>
    public const int MaxMarginTokens = 2_048;

    /// <summary>
    /// The tokens kept free in a window besides the output limit (audit 2026-12-02, V4): a thirty-second of the window, at most
    /// <see cref="MaxMarginTokens"/>. An estimate errs, and what is sent must fit the window whatever it errs by within this.
    /// </summary>
    public static int Margin(int windowTokens) => WorkingMemory.DefaultMargin(windowTokens);

    /// <summary>The most estimated tokens one tool result keeps in the projection whatever its tool's budget: a quarter of the target (V4).</summary>
    public int ResultCap => Target / 4;

    /// <summary>
    /// The budget for <paramref name="options"/>, with every value brought into its stated range. The target leaves room in the
    /// window for an answer of <paramref name="outputTokens"/> and the margin (audit 2026-12-02, V4):
    /// <c>min(⌊window × ratio⌋, cap, window − output − margin)</c>, and never below 1.
    /// </summary>
    public static ContextBudget From(CompilerOptions options, int outputTokens = 0)
    {
        if (options.WindowTokens <= 0 || options.Calibration <= 0 || outputTokens < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "A context window and a calibration factor are greater than zero, and an output limit is not negative.");
        }

        (int target, int lowWater) = WorkingMemory.Marks(options, outputTokens);
        return Derived(target, lowWater, options.Calibration);
    }

    /// <summary>
    /// This budget with the working memory's ceiling and low-water mark in place of the profile's (context pass 2B), and the lease and stub
    /// budgets derived from the ceiling as <see cref="From"/> derives them from a target.
    /// </summary>
    public ContextBudget WithMarks(int target, int lowWater) =>
        target == Target && lowWater == LowWater ? this : Derived(Math.Max(1, target), Math.Clamp(lowWater, 0, Math.Max(1, target)), Calibration) with { ReserveDenseDigits = ReserveDenseDigits };

    private static ContextBudget Derived(int target, int lowWater, decimal calibration)
    {
        int stubs = Math.Max(MinStubBudget, Math.Min(MaxStubBudget, Floor(target * StubShare)));
        return new ContextBudget(
            target,
            lowWater,
            Floor(target * LeaseShare),
            stubs,
            Floor(stubs * StubLowWaterShare),
            calibration);
    }

    /// <summary>
    /// The estimated tokens of text of <paramref name="utf16Units"/> UTF-16 code units: a third of the units,
    /// rounded up, times the calibration factor, rounded up. An estimate only ever errs towards more.
    /// </summary>
    public int EstimateTokens(int utf16Units)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(utf16Units);
        int thirds = (utf16Units + UnitsPerToken - 1) / UnitsPerToken;
        return Calibration == 1m ? thirds : (int)Math.Ceiling(thirds * Calibration);
    }

    private static int Floor(decimal value) => (int)Math.Floor(value);
}
