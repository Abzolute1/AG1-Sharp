using Ag1.Domain.Ports;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// What the harness works out of the journal for each request's tail, reading receipts: the progress checkpoint, and the goal's plan
/// with how much of its specification has been read (2026-12-10). Refreshed before each request of a turn.
/// </summary>
internal sealed class RequestNotes
{
    private readonly ProgressCheckpoint _checkpoint = new();
    private readonly ReadCoverage _coverage = new();

    /// <summary>The checkpoint's line, when one is due.</summary>
    public IReadOnlyList<string> Checkpoint { get; private set; } = [];

    /// <summary>The <c>&lt;plan&gt;</c> section's lines; none for a goal without a plan.</summary>
    public IReadOnlyList<string> Plan { get; private set; } = [];

    /// <summary>Starts a turn: the checkpoint counts from what the goal has done so far, and nothing is shown until refreshed.</summary>
    public async Task StartAsync(SessionRecord record, IBlobStore blobs, CancellationToken cancellationToken)
    {
        await _checkpoint.StartAsync(record, blobs, cancellationToken).ConfigureAwait(false);
        (Checkpoint, Plan) = ([], []);
    }

    /// <summary>Works the lines out again for the next request.</summary>
    public async Task RefreshAsync(SessionRecord record, IBlobStore blobs, CancellationToken cancellationToken)
    {
        Checkpoint = await _checkpoint.LineAsync(record, blobs, cancellationToken).ConfigureAwait(false) is { } line ? [line] : [];
        Plan = await PlanTail.LinesAsync(record, blobs, _coverage, cancellationToken).ConfigureAwait(false);
    }
}
