using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// Taint across a <c>task</c> call, both ways (design spec §7.9, SI-07; audit 2026-12-02 K3). Taint only ever spreads: a child
/// of a tainted parent starts tainted, since its prompt and references may carry what the parent read from outside; and a
/// tainted child taints its parent when it ends, since its answer may carry what it read. Nothing a child hands back is
/// clean because it passed through another session. The source classes travel with the taint, for an approver to be shown.
/// </summary>
internal static class ChildTaint
{
    /// <summary>The source named when the other side is tainted with no source recorded.</summary>
    public const string ParentSource = "subagent:parent", ChildSource = "subagent:child";

    /// <summary>
    /// The taint a child takes from <paramref name="parent"/>: each of the parent's sources the child does not hold yet, when the
    /// parent is tainted; none when it is not.
    /// </summary>
    public static IReadOnlyList<EventPayload> Inherited(SessionRecord parent, SessionRecord child) =>
        Spread(parent, child, ParentSource, operation: null);

    /// <summary>
    /// The taint <paramref name="parent"/> takes from a child that ended: each of the child's sources the parent does not hold yet,
    /// bound to the parent's <c>task</c> operation, when the child is tainted; none when it is not.
    /// </summary>
    public static IReadOnlyList<EventPayload> Returned(SessionRecord child, SessionRecord parent, SubagentId id, OperationId operation) =>
        Spread(child, parent, ChildSource + ":" + TypedId.Format(id), operation);

    private static List<EventPayload> Spread(SessionRecord from, SessionRecord to, string fallback, OperationId? operation)
    {
        if (!from.Tainted)
        {
            return [];
        }

        List<EventPayload> taint = [.. from.TaintSources.Where(source => !to.TaintSources.Contains(source, StringComparer.Ordinal)).Select(source => new SessionTainted(source, operation))];
        if (taint.Count == 0 && !to.Tainted)
        {
            // Tainted, with no source the other side lacks: the taint itself still crosses.
            taint.Add(new SessionTainted(fallback, operation));
        }

        return taint;
    }
}
