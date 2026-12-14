using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Working;

/// <summary>The scheduler's decision for one compile (context pass 2B).</summary>
/// <param name="Permit">What the compile may do.</param>
/// <param name="Trigger">What a rewrite it makes is for.</param>
/// <param name="IdleSeconds">For a cold cache: how long the session had sent nothing.</param>
internal sealed record RewritePlan(RewritePermit Permit, RewriteTrigger Trigger, long? IdleSeconds = null)
{
    /// <summary>A request within a turn: append only.</summary>
    public static RewritePlan AppendOnly { get; } = new(RewritePermit.AppendOnly, RewriteTrigger.None);

    /// <summary>A request at a prompt boundary: a rewrite when the view is over its ceiling.</summary>
    public static RewritePlan PromptBoundary { get; } = new(RewritePermit.Rewrite, RewriteTrigger.PromptBoundary);

    /// <summary>A request within a turn whose successor would not fit: a rewrite down to the low-water mark.</summary>
    public static RewritePlan Headroom { get; } = new(RewritePermit.Rewrite, RewriteTrigger.Headroom);

    /// <summary>
    /// Whether the results that arrived since the last request are set aside, largest first, while the request is above the trigger of R7
    /// (the live campaign of 2026-12-04): asked only when the compile, after any summary, still would not fit the window.
    /// </summary>
    public bool FitArrivals { get; init; }

    /// <summary>
    /// The share of the trigger of R7 the results that arrived are set aside down to, in the estimate's units: below 1 when the server's
    /// exact count found the request larger than its estimate, so that the line holds by the count the gate decides by (the second live
    /// campaign of 2026-12-04, row D-P8-85).
    /// </summary>
    public decimal ArrivalScale { get; init; } = 1m;

    /// <summary>
    /// Whether every whole tool result in view may be set aside, sent before or not, protected or not, largest first, down to the same line
    /// (row D-P8-96): the last resort before <c>AG1-CTX-001</c> when setting aside what arrived was not enough. A result is never kept whole
    /// at a size that cannot be sent; a leased result stays whole, as its lease says.
    /// </summary>
    public bool SetAsideAll { get; init; }

    /// <summary>Whether the compile may change what was sent when it is over its ceiling.</summary>
    public bool MayRewrite => Permit != RewritePermit.AppendOnly;
}
