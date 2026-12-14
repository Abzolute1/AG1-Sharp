namespace Ag1.Cli.Commands;

/// <summary>The kinds of a timeline's entries, as <c>--json</c> spells them.</summary>
internal static class TimelineKinds
{
    public const string SessionCreated = "session.created";
    public const string SessionSuspended = "session.suspended";
    public const string SessionResumed = "session.resumed";
    public const string SessionClosed = "session.closed";
    public const string TurnStarted = "turn.started";
    public const string TurnEnded = "turn.ended";
    public const string Request = "request.answered";
    public const string Retry = "request.retried";
    public const string Rebased = "context.rebased";
    public const string CompactionStarted = "compaction.started";
    public const string CompactionActivated = "compaction.activated";
    public const string CompactionAbandoned = "compaction.abandoned";
    public const string GuardBlocked = "guard.blocked";
    public const string GoalStarted = "goal.started";
    public const string GoalPlanSubmitted = "goal.planSubmitted";
    public const string PlanAccepted = "goal.planAccepted";
    public const string PlanRejected = "goal.planRejected";
    public const string GoalVerifying = "goal.verifying";
    public const string GoalExecuting = "goal.executing";
    public const string GoalCommitting = "goal.committing";
    public const string GoalCompleted = "goal.completed";
    public const string GoalReviewRequired = "goal.reviewRequired";
    public const string GoalCommitRejected = "goal.commitRejected";
    public const string GoalStalled = "goal.stalled";
    public const string GoalResumed = "goal.resumed";
    public const string GoalPaused = "goal.paused";
    public const string GoalReviewAccepted = "goal.reviewAccepted";
    public const string GoalReviewReturned = "goal.reviewReturned";
    public const string GoalAbandoned = "goal.abandoned";
}
