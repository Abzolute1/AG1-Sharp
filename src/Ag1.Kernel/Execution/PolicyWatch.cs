using Ag1.Domain.Authority;
using Ag1.Domain.Policy;

namespace Ag1.Kernel.Execution;

/// <summary>
/// What a running turn knows of a policy change that committed after it was admitted (design spec §7.6;
/// revision 19, S-P3-24). The Host signals it outside the session's mailbox. A question that is being shown is
/// withdrawn at once and its approval voided; later questions of the turn are bound to the new revision; and each
/// decision takes the stricter of the admitted policy and the current one.
/// </summary>
internal sealed class PolicyWatch
{
    private readonly Lock _gate = new();
    private PolicyDocument? _current;
    private Waiter? _waiter;

    /// <summary>The policy that committed after the turn was admitted; null while there is none.</summary>
    public PolicyDocument? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// Tells the turn that <paramref name="current"/> committed. Completes with 1 once a question that was being
    /// shown has been withdrawn and its voiding journaled, with 0 when none was being shown.
    /// </summary>
    public Task<int> SignalAsync(PolicyDocument current)
    {
        Waiter? waiting;
        lock (_gate)
        {
            _current = current;
            (waiting, _waiter) = (_waiter, null);
        }

        if (waiting is null)
        {
            return Task.FromResult(0);
        }

        waiting.Changed.TrySetResult(current);
        return waiting.Voided.Task;
    }

    /// <summary>
    /// Registers a question being shown under <paramref name="bound"/>. Its <see cref="Waiter.Changed"/>
    /// completes when the policy changes, at once if it already has.
    /// </summary>
    public Waiter Wait(PolicyRevision bound)
    {
        var waiter = new Waiter();
        lock (_gate)
        {
            if (_current is { } changed && changed.Revision != bound)
            {
                waiter.Changed.TrySetResult(changed);
            }
            else
            {
                _waiter = waiter;
            }
        }

        return waiter;
    }

    /// <summary>Ends a question's registration when it was answered, expired or withdrawn for another reason.</summary>
    public void Done(Waiter waiter)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_waiter, waiter))
            {
                _waiter = null;
            }
        }

        waiter.Voided.TrySetResult(0);
    }

    /// <summary>One question being shown.</summary>
    public sealed class Waiter
    {
        /// <summary>Completes with the new policy when it changes while the question is shown.</summary>
        public TaskCompletionSource<PolicyDocument> Changed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes with 1 once the voiding is journaled, or 0 when the question ended otherwise.</summary>
        public TaskCompletionSource<int> Voided { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
