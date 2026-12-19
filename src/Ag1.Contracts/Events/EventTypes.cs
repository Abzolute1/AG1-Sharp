namespace Ag1.Contracts.Events;

/// <summary>
/// The event type names: journal schema version 1 (design spec P1.4 item 6) and the workspace-stream events
/// added by schema version 2 (P2.4 contract 8).
/// </summary>
public static class EventTypes
{
    public const string JournalEpochOpened = "journal.epoch_opened";
    public const string JournalEpochClosed = "journal.epoch_closed";
    public const string JournalRecoveryCompleted = "journal.recovery_completed";

    public const string SessionCreated = "session.created";
    public const string SessionSuspended = "session.suspended";
    public const string SessionResumed = "session.resumed";
    public const string SessionClosed = "session.closed";
    public const string SessionWorkspaceMutated = "session.workspace_mutated";
    public const string SessionPolicyChanged = "session.policy_changed";

    /// <summary>A session's access level changed while it lives (2026-12-03); journal schema 12.</summary>
    public const string SessionModeChanged = "session.mode_changed";

    public const string OpProposed = "op.proposed";
    public const string OpApprovalRequired = "op.approval_required";
    public const string OpAuthorized = "op.authorized";
    public const string OpDenied = "op.denied";
    public const string OpExpired = "op.expired";
    public const string OpVoided = "op.voided";
    public const string OpStarted = "op.started";
    public const string OpSucceeded = "op.succeeded";
    public const string OpFailed = "op.failed";
    public const string OpCancelled = "op.cancelled";
    public const string OpInterrupted = "op.interrupted";
    public const string OpEffectResolved = "op.effect_resolved";

    public const string ApprovalRequested = "approval.requested";
    public const string ApprovalGranted = "approval.granted";
    public const string ApprovalDenied = "approval.denied";
    public const string ApprovalExpired = "approval.expired";
    public const string ApprovalVoided = "approval.voided";
    public const string ApprovalConsumed = "approval.consumed";
    public const string ApprovalControlRequested = "approval.control_requested";
    public const string ApprovalControlConsumed = "approval.control_consumed";

    public const string TicketIssued = "ticket.issued";
    public const string TicketConsumed = "ticket.consumed";
    public const string TicketVoided = "ticket.voided";

    public const string WorkspaceGranted = "workspace.granted";
    public const string WorkspaceRevoked = "workspace.revoked";
    public const string ToolchainGranted = "toolchain.granted";
    public const string ToolchainRevoked = "toolchain.revoked";
    public const string ContainmentLaunched = "containment.launched";
    public const string ContainmentExited = "containment.exited";

    // Journal schema 3: turns, taint and the policy stream.
    public const string TurnStarted = "turn.started";
    public const string ContextCompiled = "context.compiled";
    public const string TurnModelRequested = "turn.model_requested";
    public const string TurnModelResponded = "turn.model_responded";
    public const string TurnRetryScheduled = "turn.retry_scheduled";
    public const string TurnResponseDiscarded = "turn.response_discarded";
    public const string TurnEnded = "turn.ended";

    // Journal schema 11: the cost meter (2026-12-03).
    public const string ModelUsageRecorded = "turn.model_usage";
    public const string SessionTainted = "session.tainted";
    public const string PolicyRuleAdded = "policy.rule_added";
    public const string PolicyRuleRemoved = "policy.rule_removed";
    public const string PolicyModeChanged = "policy.mode_changed";

    // Journal schema 8: Windows Hello (plan revision 92, C36).
    public const string PolicyHelloChanged = "policy.hello_changed";

    // Journal schema 4: artifacts and the reduction ledger of context virtualization.
    public const string ArtifactRecorded = "artifact.recorded";
    public const string ContextRecorded = "context.recorded";
    public const string ContextMigrated = "context.migrated";
    public const string ContextReduced = "context.reduced";
    public const string ContextRebased = "context.rebased";
    public const string ContextCalibrated = "context.calibrated";
    public const string ContextCalibrationSeeded = "context.calibration_seeded";

    // Journal schema 4: what the Host sends to the network for a tool, and the origins a policy lists.
    public const string EgressRequested = "egress.requested";
    public const string EgressDenied = "egress.denied";
    public const string EgressCompleted = "egress.completed";
    public const string EgressFailed = "egress.failed";
    public const string PolicyEgressAdded = "policy.egress_added";
    public const string PolicyEgressRemoved = "policy.egress_removed";

    // Journal schema 6: goals and their plans (P4.4 contracts 1, 10, 16).
    public const string GoalStarted = "goal.started";
    public const string GoalPlanSubmitted = "goal.plan_submitted";
    public const string PlanAccepted = "plan.accepted";
    public const string PlanRejected = "plan.rejected";
    public const string GoalVerifying = "goal.verifying";
    public const string GoalExecuting = "goal.executing";
    public const string GoalCommitting = "goal.committing";
    public const string GoalCompleted = "goal.completed";
    public const string GoalReviewRequired = "goal.review_required";
    public const string GoalCommitRejected = "goal.commit_rejected";
    public const string GoalStalled = "goal.stalled";
    public const string GoalResumed = "goal.resumed";

    /// <summary>The owner paused an executing or verifying goal (journal schema 13).</summary>
    public const string GoalPaused = "goal.paused";
    public const string GoalReviewAccepted = "goal.review_accepted";
    public const string GoalReviewReturned = "goal.review_returned";
    public const string GoalAbandoned = "goal.abandoned";

    // Journal schema 16 (2026-12-10): a plan drafted while reading, revised while working, and each step's check.
    public const string PlanDrafted = "plan.drafted";
    public const string PlanRevised = "plan.revised";
    public const string PlanStepChecked = "plan.step_checked";

    // Journal schema 6: task state, its focus, and the todo list (P4.4 contracts 2, 3).
    public const string TaskAdded = "task.added";
    public const string TaskUpdated = "task.updated";
    public const string TaskResolved = "task.resolved";
    public const string TaskSuperseded = "task.superseded";
    public const string TaskFocusSet = "task.focus_set";
    public const string TodoAdded = "todo.added";
    public const string TodoUpdated = "todo.updated";

    // Journal schema 6: memory, episodes and leases (P4.4 contracts 4 to 6).
    public const string MemoryWritten = "memory.written";
    public const string EpisodeOpened = "episode.opened";
    public const string EpisodeClosed = "episode.closed";
    public const string LeaseGranted = "lease.granted";
    public const string LeaseReleased = "lease.released";

    // Journal schema 6: subagents and background jobs (P4.4 contracts 14, 15).
    public const string SubagentSpawned = "subagent.spawned";
    public const string SubagentRunning = "subagent.running";
    public const string SubagentCheckpointed = "subagent.checkpointed";
    public const string SubagentCompleted = "subagent.completed";
    public const string SubagentFailed = "subagent.failed";
    public const string SubagentCancelled = "subagent.cancelled";
    public const string SubagentSuspended = "subagent.suspended";
    public const string JobIntent = "job.intent";
    public const string JobRunning = "job.running";
    public const string JobExited = "job.exited";
    public const string JobUnknown = "job.unknown";

    // Journal schema 8: that a secret was set or deleted, never its value (P6.4 contract 5; plan revision 90, C35).
    public const string SecretSet = "secret.set";

    public const string SecretDeleted = "secret.deleted";

    // Journal schema 9: MCP servers and their tools, on the policy stream (P7.4 contracts 3, 4 and 10; plan revision 109, C8).
    public const string McpServerRegistered = "mcp.server_registered";

    public const string McpServerDrifted = "mcp.server_drifted";

    public const string McpToolApproved = "mcp.tool_approved";

    public const string McpToolDrifted = "mcp.tool_drifted";

    /// <summary>A session's call of an MCP tool, with its operation (plan revision 112, design notes C11).</summary>
    public const string McpCalled = "mcp.called";

    // Journal schema 6: verification receipts and the budget ledger (P4.4 contracts 8, 11).
    public const string VerifyRecorded = "verify.recorded";
    public const string BudgetReserved = "budget.reserved";
    public const string BudgetSettled = "budget.settled";
    public const string BudgetUnresolved = "budget.unresolved";
    public const string BudgetReviewed = "budget.reviewed";

    // Journal schema 6: compaction, the repetition guard and undo (P4.4 contracts 12, 13, 18).
    public const string CompactionReserved = "compaction.reserved";
    public const string CompactionActivated = "compaction.activated";
    public const string CompactionAbandoned = "compaction.abandoned";
    public const string GuardObserved = "guard.observed";
    public const string GuardBlocked = "guard.blocked";
    public const string GuardCleared = "guard.cleared";
    public const string UndoCompleted = "undo.completed";
    public const string UndoNotApplied = "undo.not_applied";

    // The decision card of 2026-12-10: replies offered for a question that ended a turn, and the owner's answer to them.
    public const string OfferMade = "offer.made";
    public const string OfferAnswered = "offer.answered";
    // Journal schema 16: skills (2026-12-10).
    public const string SkillLoaded = "skill.loaded";

    /// <summary>The skills the owner's request at a turn's start is for.</summary>
    public const string SkillSuggested = "skill.suggested";

    /// <summary>A completed image action in the conversation, independent of any text model.</summary>
    public const string SessionImageCreated = "session.image_created";

    /// <summary>
    /// A family no event type is ever named in. The registry refuses to register a type in it, so a name in this
    /// family, such as the tests' sentinel, is certain never to be a registered type, whatever later phases add.
    /// </summary>
    public const string ReservedFamily = "reserved.";
}
