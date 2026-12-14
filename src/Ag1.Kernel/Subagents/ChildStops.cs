using System.Collections.Concurrent;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Subagents;

/// <summary>
/// The stops of the children that run now (plan revision 89, design notes C34). A child's run registers
/// its stop while it runs. The owner's stop cancels it at once, outside the session's mailbox, which the parent turn holds;
/// the child then ends as cancelled, said to be stopped by the owner, and the parent turn goes on. Stopping only takes a child
/// away; it never starts anything. A parallel step stops its other children the same way once enough of them succeeded
/// (parallel subagents of 2026-12-03), with its own reason.
/// </summary>
public sealed class ChildStops
{
    /// <summary>Why a child the owner stopped ended.</summary>
    public const string ByOwner = "the owner stopped it";

    private readonly ConcurrentDictionary<SubagentId, CancellationTokenSource> _running = new();
    private readonly ConcurrentDictionary<SubagentId, string> _reasons = new();

    /// <summary>Stops the child <paramref name="id"/> if it runs; false when it does not.</summary>
    public bool Stop(SubagentId id) => Stop(id, ByOwner);

    /// <summary>How many children run now, across the session and its children.</summary>
    public int Count => _running.Count;

    /// <summary>The children that run now, for a test.</summary>
    internal IReadOnlyCollection<SubagentId> Running => [.. _running.Keys];

    /// <summary>Stops the child <paramref name="id"/> for <paramref name="reason"/> if it runs; false when it does not.</summary>
    internal bool Stop(SubagentId id, string reason)
    {
        if (!_running.TryGetValue(id, out CancellationTokenSource? stop))
        {
            return false;
        }

        _reasons[id] = reason;
        try
        {
            stop.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            // The run had just ended.
            _reasons.TryRemove(id, out _);
            return false;
        }
    }

    /// <summary>A run of <paramref name="id"/> begins; <paramref name="stop"/> ends it.</summary>
    internal void Register(SubagentId id, CancellationTokenSource stop) => _running[id] = stop;

    /// <summary>The run of <paramref name="id"/> ended.</summary>
    internal void Unregister(SubagentId id) => _running.TryRemove(id, out _);

    /// <summary>Why <paramref name="id"/>'s run was stopped, by the owner or by its step; null when nobody stopped it. Asked once, as it ends.</summary>
    internal string? StoppedFor(SubagentId id) => _reasons.TryRemove(id, out string? reason) ? reason : null;
}
