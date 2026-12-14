using Ag1.Contracts.Events;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Subagents;

namespace Ag1.Kernel.Review;

/// <summary>
/// The tap on a reviewer's journal (2026-12-10): the supervision every child has (its checkpoints on the parent's stream, the goal's
/// budget for each request, three identical calls), and the review's own end: once its verdict is final, the next model request is not
/// sent and the reviewer's turn is stopped.
/// </summary>
internal sealed class ReviewTap : IJournalTap
{
    private readonly VerdictDesk _desk;
    private readonly CancellationTokenSource _stop;

    public ReviewTap(VerdictDesk desk, CancellationTokenSource stop)
    {
        _desk = desk;
        _stop = stop;
    }

    /// <summary>The supervisor of the reviewer's current turn.</summary>
    public ChildSupervisor? Supervisor { get; set; }

    /// <summary>Whether the tap ended the reviewer's turn because its verdict was final.</summary>
    public bool Ended { get; private set; }

    public async ValueTask BeforeAsync(IReadOnlyList<EventPayload> batch)
    {
        if (_desk.Final is not null && batch.OfType<TurnModelRequested>().Any())
        {
            Ended = true;
            await _stop.CancelAsync().ConfigureAwait(false);
            throw new OperationCanceledException("The review's verdict is final.", _stop.Token);
        }

        if (Supervisor is { } supervisor)
        {
            await supervisor.BeforeAsync(batch).ConfigureAwait(false);
        }
    }

    public ValueTask AfterAsync(IReadOnlyList<EventPayload> batch) => Supervisor?.AfterAsync(batch) ?? ValueTask.CompletedTask;
}
