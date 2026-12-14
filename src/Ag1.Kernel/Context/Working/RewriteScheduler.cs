using Ag1.Contracts.Events;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context.Working;

/// <summary>
/// When the sent context may be rewritten (context pass 2B; audit 2026-12-02, section R, decision 2). Every rewrite of what was sent discards
/// the provider's prompt cache from the first change on — money on a hosted model, seconds of re-reading on a local one — so between
/// rewrites the prefix only grows, byte for byte. A rewrite happens only: (a) at a prompt boundary, when the view is over its ceiling, and
/// then down to the deep low-water mark in one step; (b) when the provider's cache has gone cold since the last request, where it costs
/// nothing; (c) within a turn, when the next request would not fit, as a guard. Never a small trim per call.
/// </summary>
internal static class RewriteScheduler
{
    /// <summary>The fewest tokens the guard expects a request to grow by, whatever was measured.</summary>
    public const int LeastGrowth = 1_024;

    /// <summary>The plan of request <paramref name="number"/> of a turn, at <paramref name="now"/>.</summary>
    public static RewritePlan Plan(int number, DateTimeOffset now, WorkingRecord record, KernelOptions options)
    {
        PromptCacheFacts cache = options.CacheFacts;
        if (record.LastRequestUtc is { } last && cache.Lifetime is { } lifetime && now - last > lifetime)
        {
            return new RewritePlan(RewritePermit.Cold, RewriteTrigger.ColdCache, (long)(now - last).TotalSeconds);
        }

        if (number != 1)
        {
            return RewritePlan.AppendOnly;
        }

        // A provider whose cache never worked loses nothing at a prompt boundary either: the boundary is a free rewrite.
        return record.Responses > 0 && WorkingPolicy.RewritesFree(options, record)
            ? new RewritePlan(RewritePermit.Cold, RewriteTrigger.ColdCache)
            : RewritePlan.PromptBoundary;
    }

    /// <summary>
    /// Whether, within a turn, the request after <paramref name="compiled"/> would not fit (c): its estimate, the largest growth of a request
    /// lately (at least <see cref="LeastGrowth"/>, at most a quarter of the window), the answer's reserve and the margin above the window;
    /// or its estimate above the hard limit of the working memory, the ceiling and one more rewrite's step of the view. On a small window
    /// the first decides; on a large one the second keeps a long turn from growing the view far past its ceiling.
    /// </summary>
    /// <remarks>
    /// The window counts the whole request; the hard limit, like the target it is drawn from, only what the target measures: where the
    /// harness states stand outside it (<see cref="CompileOptions.StatesOffTarget"/>), the request without them (<see cref="OffTarget"/>).
    /// </remarks>
    public static bool NeedsRoom(CompiledContext compiled, long growth, long? afterRewrite = null)
    {
        WorkingMemory memory = compiled.Memory;
        long estimate = Turns.RequestGate.Figure(compiled);
        long ahead = Math.Clamp(growth, LeastGrowth, Math.Max(LeastGrowth, memory.Window / 4));
        long offTarget = OffTarget(compiled.Compiled);
        long counted = estimate - (compiled.UnprovenFactor is { } prior ? (long)Math.Ceiling(offTarget / prior) : offTarget);
        return estimate + ahead + memory.Output + memory.Margin > memory.Window || counted > HardLimit(memory, afterRewrite);
    }

    /// <summary>
    /// What of a compiled request's estimate its target did not measure (<see cref="CompileStats.OffTarget"/>), as its journaled report gives
    /// it: the estimate less the figure the report's headroom or over-target was taken from. 0 where the target measures the whole request,
    /// and for a compile that reported nothing.
    /// </summary>
    public static long OffTarget(ContextCompiled compiled) =>
        compiled.Compile is { } report ? compiled.Stats.EstimatedTokens - (report.Target - report.Headroom + report.OverTargetTokens) : 0;

    /// <summary>
    /// The most a view grows to within a turn before the guard rewrites it: the ceiling and one rewrite's step more; and when the last
    /// rewrite could not bring the view that low, one step above where it left it, so that a view held up by what the model needs now is
    /// not rewritten again and again for nothing.
    /// </summary>
    public static long HardLimit(WorkingMemory memory, long? afterRewrite = null)
    {
        long step = Math.Max(0, memory.Target - memory.LowWater);
        return Math.Max((long)memory.Target + step, (afterRewrite ?? 0) + step);
    }
}
