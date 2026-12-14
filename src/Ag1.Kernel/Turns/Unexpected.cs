using System.Runtime.InteropServices;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// What the Kernel does with an exception it did not expect (design spec §7.2, class <c>Bug</c>; audit 2026-12-02 K2, K5).
/// A defect in one turn or one mailbox item ends that turn or that item, and the session goes on. Only the failures after
/// which the process itself cannot be trusted are let through: memory exhausted, the stack overflowed, or memory corrupted.
/// </summary>
internal static class Unexpected
{
    /// <summary>Whether <paramref name="failure"/> leaves the process in a state no code should continue from.</summary>
    public static bool IsFatal(Exception failure) =>
        failure is OutOfMemoryException or StackOverflowException or AccessViolationException or SEHException;

    /// <summary>The task of <paramref name="work"/>, which carries whatever the work ends with, whether it throws at once or later.</summary>
    public static Task<T> Start<T>(Func<Task<T>> work)
    {
        try
        {
            return work();
        }
        catch (Exception thrown) when (!IsFatal(thrown))
        {
            return Task.FromException<T>(thrown);
        }
    }

    /// <summary>The operations of the session that have not reached a terminal state, by id.</summary>
    public static HashSet<OperationId> Open(SessionRecord record) =>
        [.. record.Operations.Where(static operation => !OperationMachine.IsTerminal(operation.State)).Select(static operation => operation.Id)];

    /// <summary>
    /// Settles every operation a turn left open, other than those in <paramref name="before"/>, which were open before it began:
    /// one that started is interrupted with its effect unknown, since its request may have left; one that did not start is
    /// cancelled with no effect. A turn ends with nothing of its own still running (design spec §7.1 CO-4: a cancelled
    /// operation is never silently dropped). Waiting on an approval, an operation is left to the journal's own rules.
    /// </summary>
    public static async Task SettleOpenAsync(SessionJournal journal, IReadOnlySet<OperationId> before)
    {
        EventPayload[] settles =
        [
            .. journal.Record.Operations
                .Where(operation => !before.Contains(operation.Id))
                .OrderBy(static operation => operation.Id.Value)
                .Select(static operation => operation.State switch
                {
                    OperationState.Started => new OpInterrupted(operation.Id, EffectCertainty.Unknown),
                    OperationState.Proposed or OperationState.Authorized => (EventPayload)new OpCancelled(operation.Id, EffectCertainty.None),
                    _ => null,
                })
                .OfType<EventPayload>(),
        ];
        if (settles.Length > 0)
        {
            await journal.AppendAsync(settles).ConfigureAwait(false);
        }
    }
}
