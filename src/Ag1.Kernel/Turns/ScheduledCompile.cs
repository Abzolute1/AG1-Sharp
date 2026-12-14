using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// The compile of one request under the rewrite scheduler (context pass 2B): planned (append only within a turn, a rewrite at a prompt
/// boundary over the ceiling, a free rewrite on a cold cache); compiled; rewritten down to the low-water mark when, within a turn, the next
/// request would not fit (the guard); and summarised as the last resort when even that leaves it above the trigger of R7 or the window.
/// The turn loop and the offline sweep both compile through here, so what the sweep measures is what a session does.
/// </summary>
internal static class ScheduledCompile
{
    /// <summary>The compiled request number <paramref name="number"/> of a turn, at <paramref name="now"/>.</summary>
    /// <param name="number">The request's number within its turn.</param>
    /// <param name="now">The time, against which the provider's cache is judged cold.</param>
    /// <param name="record">The session's record.</param>
    /// <param name="options">The kernel's settings.</param>
    /// <param name="compile">Compiles the request under a plan, with an exact count where one is taken.</param>
    /// <param name="compact">Tries one summarising compaction for a request; true when one was activated.</param>
    public static async Task<CompiledContext> RunAsync(int number, DateTimeOffset now, SessionRecord record, KernelOptions options, Func<RewritePlan, Task<CompiledContext>> compile, Func<CompiledContext, Task<bool>> compact)
    {
        RewritePlan plan = RewriteScheduler.Plan(number, now, record.Working, options);
        CompiledContext compiled = await compile(plan).ConfigureAwait(false);
        if (!plan.MayRewrite && RewriteScheduler.NeedsRoom(compiled, record.Working.GrowthPerRequest, record.Working.AfterRewrite))
        {
            // (c) The guard: the next request would not fit, so this one is rewritten, once and deep, while there is room to do it well.
            plan = RewritePlan.Headroom;
            compiled = await compile(plan).ConfigureAwait(false);
        }

        if (RequestGate.Summarises(compiled) && await compact(compiled).ConfigureAwait(false))
        {
            // R1 to R6 could not bring the request under the trigger of R7, or under the window; the summary stands for the earlier
            // messages now (plan revision 48, C4; audit 2026-12-02, V4, X7). Over its target and under the trigger, a request is sent.
            compiled = await compile(plan.MayRewrite ? plan : RewritePlan.Headroom).ConfigureAwait(false);
        }

        // What no rung and no summary could reduce is too large: the results that arrived since the last request, never sent, are set
        // aside, largest first, rather than the turn ending with AG1-CTX-001 (the live campaign of 2026-12-04). The line is drawn in the
        // estimate's units; where the server counted the request larger than its estimate, it is drawn lower by as much, and drawn again
        // while a new count still finds the request too large (the second live campaign of 2026-12-04, row D-P8-85).
        decimal scale = 1m;
        for (int pass = 0; pass < MaxArrivalPasses && !RequestGate.Fits(compiled) && (pass == 0 || Scale(compiled) < 1m); pass++)
        {
            scale *= Scale(compiled);
            compiled = await compile((compiled.Plan ?? plan) with { FitArrivals = true, ArrivalScale = scale }).ConfigureAwait(false);
        }

        // Still too large: every whole result in view may be set aside, protected or sent before, largest first, under a rewrite (row
        // D-P8-96). What no reduction takes away is then the system part, the owner's message and the answers, never a tool's output.
        for (int pass = 0; pass < MaxArrivalPasses && !RequestGate.Fits(compiled) && (pass == 0 || Scale(compiled) < 1m); pass++)
        {
            scale *= Scale(compiled);
            RewritePlan basis = compiled.Plan ?? plan;
            compiled = await compile((basis.MayRewrite ? basis : RewritePlan.Headroom) with { FitArrivals = true, SetAsideAll = true, ArrivalScale = scale }).ConfigureAwait(false);
        }

        return compiled;
    }

    /// <summary>How often the results that arrived are set aside again, each time to a line the latest count drew.</summary>
    private const int MaxArrivalPasses = 3;

    /// <summary>The estimate over the figure the gate decides by: below 1 when the server's count found more tokens than the estimate.</summary>
    private static decimal Scale(CompiledContext compiled)
    {
        long estimate = compiled.Compiled.Stats.EstimatedTokens;
        long figure = RequestGate.Figure(compiled);
        return figure > estimate && estimate > 0 ? (decimal)estimate / figure : 1m;
    }
}
