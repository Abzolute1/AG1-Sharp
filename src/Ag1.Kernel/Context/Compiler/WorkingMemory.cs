namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// How much of the model's window a session works in, decided in this one place (audit 2026-12-02, seam for pass 2B): the working target
/// a compile reduces under, the low-water mark a rebase reduces to, the margin an estimate is allowed to err by, and the trigger above which
/// a summary is the last resort (X7). Target and low water are part of the configuration key, so a later pass that sets them per model or
/// per session changes them only at a rebase; margin and trigger decide only when to compact or refuse, never a byte of what is sent.
/// </summary>
/// <param name="Window">The model's context window.</param>
/// <param name="Output">
/// The room an answer is always left (row D-P8-95): the output floor, what a request is planned against. A request is sent with the room that
/// actually remains after its prompt and the margin, at most <see cref="Ceiling"/> (<see cref="LimitFor(long)"/>).
/// </param>
/// <param name="Target">The working target <c>T</c>.</param>
/// <param name="LowWater">The low-water mark <c>L</c>.</param>
/// <param name="Margin">The tokens kept free besides the output limit, for what an estimate may err by.</param>
internal sealed record WorkingMemory(int Window, int Output, int Target, int LowWater, int Margin)
{
    /// <summary>The share of the window above which a request is summarised whatever else would fit, as the reference's virtualised trigger.</summary>
    public const decimal TriggerShare = 0.84m;

    /// <summary>
    /// The least room an answer is planned with (row D-P8-95): a request is compiled to leave the window this much and the margin, and is sent
    /// with whatever more there is, up to the session's output limit. 8,192 tokens hold an answer that writes a file of about 24 KB with its
    /// reasoning, eight times the longest answer the measured local runs of 2026-12-04 gave, and it is the output limit of a Kernel no provider
    /// configured; a profile whose own limit is lower plans against its own.
    /// </summary>
    public const int OutputFloor = 8_192;

    /// <summary>The most tokens a request is sent with as its output limit: the session's own limit (row D-P8-95). The floor when none was given.</summary>
    public int Ceiling { get; init; } = int.MinValue;

    /// <summary>The floor of an output limit of <paramref name="ceiling"/>: <see cref="OutputFloor"/>, or the limit itself when it is lower.</summary>
    public static int FloorOf(int ceiling) => Math.Max(1, Math.Min(OutputFloor, ceiling));

    /// <summary>
    /// The output limit a request estimated at <paramref name="figure"/> tokens is sent with (row D-P8-95): what remains of the window after the
    /// prompt and the margin, at most the session's limit and never below the floor. A small prompt is sent with the session's whole limit.
    /// </summary>
    public int LimitFor(long figure) => LimitFor(Window, Margin, figure, Output, Math.Max(Output, Ceiling));

    /// <summary>The output limit of a request of <paramref name="figure"/> tokens in a window of <paramref name="window"/> (row D-P8-95).</summary>
    public static int LimitFor(int window, int margin, long figure, int floor, int ceiling) =>
        (int)Math.Clamp((long)window - margin - Math.Max(0, figure), floor, Math.Max(floor, ceiling));

    /// <summary>How many pairs of estimate and count the margin needs before it is sized from them; until then it is the default.</summary>
    public const int MinPairs = 8;

    /// <summary>The percentile of the relative errors the margin covers.</summary>
    public const int Percentile = 95;

    /// <summary>
    /// The trigger of R7 (X7): <c>min(⌊0.84 × W⌋, W − output − margin)</c>, at least 1. Below it a request over its target is sent as it is,
    /// with what is over reported; above it, or when it does not fit the window, the turn summarises. A small window thus stubs, prunes and
    /// archives before it ever summarises, as the reference waits for a margin over its window.
    /// </summary>
    public int Trigger => Math.Max(1, Math.Min((int)Math.Floor(Window * TriggerShare), Window - Output - Margin));

    /// <summary>Whether a request estimated at <paramref name="estimate"/> tokens, an answer of the output floor and the margin fit the window (V4, D-P8-95).</summary>
    public bool Fits(long estimate) => estimate + Output + Margin <= Window;

    /// <summary>
    /// The working target and the low-water mark of <paramref name="options"/> (design spec §7.12.2, V4):
    /// <c>T = min(⌊W × ratio⌋, cap, W − output − default margin)</c>, never below 1, and <c>L = ⌊T × low-water ratio⌋</c>. The output is the
    /// floor an answer is planned with (row D-P8-95), not the session's whole limit.
    /// </summary>
    public static (int Target, int LowWater) Marks(CompilerOptions options, int outputTokens)
    {
        int cap = Math.Max(ContextBudget.MinCap, options.Cap ?? (options.WindowTokens >= ContextBudget.LargeWindowTokens ? ContextBudget.LargeCap : ContextBudget.SmallCap));
        int room = Math.Max(1, options.WindowTokens - outputTokens - DefaultMargin(options.WindowTokens));
        int target = Math.Min(Math.Min(Floor(options.WindowTokens * Math.Clamp(options.TargetRatio, ContextBudget.MinTargetRatio, ContextBudget.MaxTargetRatio)), cap), room);
        return (target, Floor(target * Math.Clamp(options.LowWaterRatio, ContextBudget.MinLowWaterRatio, ContextBudget.MaxLowWaterRatio)));
    }

    /// <summary>
    /// The working memory of a compile under <paramref name="options"/> and <paramref name="budget"/>, reserving <paramref name="outputTokens"/>:
    /// the margin sized from <paramref name="pairs"/>, the recent pairs of estimate and count under the compile's key, or the default when
    /// there are none to go by (the counts are not real, as a scripted model's are not, or the key is new).
    /// </summary>
    public static WorkingMemory For(KernelOptions options, ContextBudget budget, int outputTokens, IReadOnlyList<(long Estimate, long Actual)>? pairs)
    {
        int window = options.Context.WindowTokens;
        int margin = pairs is null ? DefaultMargin(window) : MarginFrom(pairs, window, outputTokens);
        return new WorkingMemory(window, outputTokens, budget.Target, budget.LowWater, margin);
    }

    /// <summary>
    /// Refuses a profile whose stable head, the system prompt and the tool definitions, takes more than half of the working target
    /// (audit 2026-12-02, V4): the conversation would have too little room to be worked in.
    /// </summary>
    /// <exception cref="Domain.Errors.Ag1Exception"><see cref="Domain.Errors.ErrorCodes.ContextTooLarge"/>: the head takes more than half of the target.</exception>
    public static void RequireRoom(int head, ContextBudget budget, KernelOptions options)
    {
        if ((long)head * 2 > budget.Target)
        {
            throw new Domain.Errors.Ag1Exception(
                Domain.Errors.ErrorCodes.ContextTooLarge,
                $"The system prompt and the tool definitions take {head} tokens, more than half of the working target of {budget.Target} tokens that a context window of {options.Context.WindowTokens} tokens leaves when an answer is always given {FloorOf(options.MaxOutputTokens)} tokens. This model profile leaves too little room for the conversation: choose a model with a larger context window, or a smaller output limit. Nothing was sent.");
        }
    }

    /// <summary>The margin until there are enough pairs to size it (V4): a thirty-second of the window, at most 2,048 tokens.</summary>
    public static int DefaultMargin(int windowTokens) => Math.Min(ContextBudget.MaxMarginTokens, Math.Max(0, windowTokens) / 32);

    /// <summary>The least margin however good the estimates were: a sixty-fourth of the window, at most 512 tokens.</summary>
    public static int FloorMargin(int windowTokens) => Math.Min(512, Math.Max(0, windowTokens) / 64);

    /// <summary>
    /// The margin from the (estimate, count) pairs of recent requests under the current key (V13). With fewer than <see cref="MinPairs"/>
    /// it is <see cref="DefaultMargin"/>. Otherwise, with <c>q</c> the 95th percentile (nearest rank) of the relative errors
    /// <c>(count − estimate) / estimate</c>, at least 0, it is <c>max(floor, ⌈q × (W − output)⌉)</c>: room for the error the estimates
    /// made in all but one request in twenty, at the largest estimate that could still be sent.
    /// </summary>
    public static int MarginFrom(IReadOnlyList<(long Estimate, long Actual)> pairs, int windowTokens, int outputTokens)
    {
        if (pairs.Count < MinPairs)
        {
            return DefaultMargin(windowTokens);
        }

        decimal[] errors = [.. pairs.Select(static pair => (decimal)(pair.Actual - pair.Estimate) / pair.Estimate).Order()];
        decimal q = Math.Max(0m, errors[Math.Max(0, (int)Math.Ceiling(errors.Length * Percentile / 100m) - 1)]);
        long sized = (long)Math.Ceiling(q * Math.Max(0, windowTokens - outputTokens));
        return (int)Math.Min(int.MaxValue, Math.Max(FloorMargin(windowTokens), sized));
    }

    private static int Floor(decimal value) => (int)Math.Floor(value);
}
