using Ag1.Contracts.Events;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Dispatches the session-stream events of journal schema 6's families (design spec P4.4 contract 19; plan
/// revision 35, design notes) to their rules. An event of a family whose rules are not built is
/// not handled here, so it reaches the final refusal of <see cref="ProjectionRules"/>.
/// </summary>
internal static class FamilyRules
{
    /// <summary>Applies <paramref name="payload"/> when it belongs to a built family; false when it does not.</summary>
    public static bool TryApply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case TaskAdded or TaskUpdated or TaskResolved or TaskSuperseded or TaskFocusSet:
                TaskStateRules.Apply(payload, session, context, tables);
                return true;
            case TodoAdded or TodoUpdated:
                TodoRules.Apply(payload, session, context, tables);
                return true;
            case EpisodeOpened or EpisodeClosed:
                EpisodeRules.Apply(payload, session, context, tables);
                return true;
            case LeaseGranted or LeaseReleased:
                LeaseRules.Apply(payload, session, context, tables);
                return true;
            case MemoryWritten written:
                MemoryRules.Write(written, session, context, tables);
                return true;
            case VerificationRecorded recorded:
                VerifyRules.Record(recorded, session, context, tables);
                return true;
            case JobIntent or JobRunning or JobExited or JobUnknown:
                JobRules.Apply(payload, session, context, tables);
                return true;
            case GoalStarted or GoalPlanSubmitted or PlanAccepted or PlanRejected or GoalVerifying or GoalExecuting or GoalAbandoned:
                GoalRules.Apply(payload, session, context, tables);
                return true;
            case PlanDrafted or PlanRevised or PlanStepChecked:
                PlanRules.Apply(payload, session, context, tables);
                return true;
            case GoalCommitting or GoalCompleted or GoalReviewRequired or GoalCommitRejected:
                CompletionRules.Apply(payload, session, context, tables);
                return true;
            case GoalStalled stalled:
                StallRules.Stall(stalled, session, context, tables);
                return true;
            case GoalPaused paused:
                StallRules.Pause(paused, session, context, tables);
                return true;
            case BudgetReserved or BudgetSettled or BudgetUnresolved:
                BudgetRules.Apply(payload, session, context, tables);
                return true;
            case GuardObserved or GuardBlocked or GuardCleared:
                GuardRules.Apply(payload, session, context, tables);
                return true;
            case GoalResumed or GoalReviewAccepted or GoalReviewReturned or BudgetReviewed or UndoCompleted or UndoNotApplied:
                DecisionRules.Apply(payload, session, context, tables);
                return true;
            case SubagentSpawned or SubagentRunning or SubagentCheckpointed or SubagentCompleted or SubagentFailed or SubagentCancelled or SubagentSuspended:
                SubagentRules.Apply(payload, session, context, tables);
                return true;
            case SkillLoaded or SkillSuggested:
                SkillRules.Apply(payload, session, tables);
                return true;
            case CompactionReserved or CompactionActivated or CompactionAbandoned:
                CompactionRules.Apply(payload, session, context, tables);
                return true;
            default:
                return false;
        }
    }
}
