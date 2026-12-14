namespace Ag1.Contracts.Events;

/// <summary>
/// The time a goal's wall-clock budget counts (plan departure of 2026-12-03, delegated): only while the Host runs and the goal's
/// session is at work, a turn open and no approval of it waiting for the user. The hours the Host is stopped, the time between turns
/// and the time a question waits for an answer are not counted, so that a goal can span a weekend with the PC off; the bound of
/// 40 hours and the 15 % kept for verification stay as they were. The Kernel and the journal count it the same way, from the events
/// of the session's stream that follow <c>goal.started</c>: the time from one event to the next counts when both were written in the
/// same writer epoch (a restart starts a new one) and the session was at work after the first.
/// </summary>
public sealed class GoalClock
{
    private bool _turnOpen;
    private int _waiting;

    /// <summary>A clock started by the goal's <c>goal.started</c>, which is written inside the goal's first turn.</summary>
    /// <param name="startedUtc">The stamped time of <c>goal.started</c>.</param>
    /// <param name="epoch">The writer epoch it was written in.</param>
    public GoalClock(DateTimeOffset startedUtc, long epoch)
    {
        LastUtc = startedUtc;
        LastEpoch = epoch;
        _turnOpen = true;
    }

    /// <summary>The milliseconds counted up to the last event.</summary>
    public long CountedMs { get; private set; }

    /// <summary>The stamped time of the last event.</summary>
    public DateTimeOffset LastUtc { get; private set; }

    /// <summary>The writer epoch of the last event.</summary>
    public long LastEpoch { get; private set; }

    /// <summary>Whether the session is at work now: a turn is open and none of its approvals waits for the user.</summary>
    public bool AtWork => _turnOpen && _waiting == 0;

    /// <summary>Takes in the next event of the session's stream.</summary>
    /// <param name="type">Its type.</param>
    /// <param name="epoch">The writer epoch it was written in.</param>
    /// <param name="occurredUtc">Its stamped time.</param>
    public void Step(string type, long epoch, DateTimeOffset occurredUtc)
    {
        CountedMs += Span(epoch, occurredUtc);
        LastUtc = occurredUtc;
        LastEpoch = epoch;
        switch (type)
        {
            case EventTypes.TurnStarted:
                _turnOpen = true;
                _waiting = 0;
                break;
            case EventTypes.TurnEnded:
                // Between turns the session waits for the user; a question left open by a turn ends with it.
                _turnOpen = false;
                _waiting = 0;
                break;
            case EventTypes.ApprovalRequested:
                _waiting++;
                break;
            case EventTypes.ApprovalGranted or EventTypes.ApprovalDenied or EventTypes.ApprovalExpired or EventTypes.ApprovalVoided:
                _waiting = Math.Max(0, _waiting - 1);
                break;
        }
    }

    /// <summary>The milliseconds counted at <paramref name="now"/> in writer epoch <paramref name="epoch"/>.</summary>
    public long ElapsedMs(DateTimeOffset now, long epoch) => CountedMs + Span(epoch, now);

    /// <summary>The time since the last event that counts: none across a restart, and none while the session waits.</summary>
    private long Span(long epoch, DateTimeOffset at) =>
        epoch == LastEpoch && AtWork && at > LastUtc ? (long)(at - LastUtc).TotalMilliseconds : 0;
}
