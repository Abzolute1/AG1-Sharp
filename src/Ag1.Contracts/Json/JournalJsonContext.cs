using System.Text.Json.Serialization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;

namespace Ag1.Contracts.Json;

/// <summary>
/// Source-generated serialisation for journal payloads: camelCase names, absent instead of null, unknown members
/// refused, every constructor parameter without a default required. No reflection, so it is safe under Native AOT.
/// Only metadata is generated: the generator's optional fast-path serialisers bypass the converters below (they
/// would write an identifier as an object), so they are not generated at all and there is exactly one way a
/// payload becomes bytes.
/// </summary>
[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    AllowDuplicateProperties = false,
    Converters =
    [
        typeof(TypedIdJsonConverter<WorkspaceId>),
        typeof(TypedIdJsonConverter<OperationId>),
        typeof(TypedIdJsonConverter<ApprovalId>),
        typeof(TypedIdJsonConverter<TicketId>),
        typeof(TypedIdJsonConverter<SessionId>),
        typeof(TypedIdJsonConverter<TurnId>),
        typeof(TypedIdJsonConverter<ArtifactId>),
        typeof(TypedIdJsonConverter<GoalId>),
        typeof(TypedIdJsonConverter<PlanId>),
        typeof(TypedIdJsonConverter<TaskEntryId>),
        typeof(TypedIdJsonConverter<TodoItemId>),
        typeof(TypedIdJsonConverter<MemoryId>),
        typeof(TypedIdJsonConverter<EpisodeId>),
        typeof(TypedIdJsonConverter<SubagentId>),
        typeof(TypedIdJsonConverter<JobId>),
        typeof(TypedIdJsonConverter<VerificationId>),
        typeof(TypedIdJsonConverter<ReservationId>),
        typeof(TypedIdJsonConverter<CompactionId>),
        typeof(Sha256DigestJsonConverter),
        typeof(PolicyRevisionJsonConverter),
        typeof(UtcTimestampJsonConverter),
        typeof(EnumNameJsonConverter<EpochState>),
        typeof(EnumNameJsonConverter<SuspendReason>),
        typeof(EnumNameJsonConverter<VoidReason>),
        typeof(EnumNameJsonConverter<AuthorizationBasis>),
        typeof(EnumNameJsonConverter<EffectCertainty>),
        typeof(EnumNameJsonConverter<ContainmentTier>),
        typeof(EnumNameJsonConverter<TurnOutcome>),
        typeof(EnumNameJsonConverter<StopReason>),
        typeof(EnumNameJsonConverter<ModelUsageSource>),
        typeof(EnumNameJsonConverter<ErrorClass>),
        typeof(EnumNameJsonConverter<SessionMode>),
        typeof(EnumNameJsonConverter<PredicateKind>),
        typeof(EnumNameJsonConverter<Rung>),
        typeof(EnumNameJsonConverter<ArtifactKind>),
        typeof(EnumNameJsonConverter<RebaseReason>),
        typeof(EnumNameJsonConverter<MarkerKind>),
        typeof(EnumNameJsonConverter<WorkingMode>),
        typeof(EnumNameJsonConverter<WorkingReason>),
        typeof(EnumNameJsonConverter<RewriteTrigger>),
        typeof(EnumNameJsonConverter<ModelEffort>),
        typeof(EnumNameJsonConverter<GoalMode>),
        typeof(EnumNameJsonConverter<ReviewReason>),
        typeof(EnumNameJsonConverter<CommitRejection>),
        typeof(EnumNameJsonConverter<StallReason>),
        typeof(EnumNameJsonConverter<VerifierKind>),
        typeof(EnumNameJsonConverter<TaskEntryKind>),
        typeof(EnumNameJsonConverter<Confidence>),
        typeof(EnumNameJsonConverter<TodoStatus>),
        typeof(EnumNameJsonConverter<MemoryScope>),
        typeof(EnumNameJsonConverter<EpisodeOutcome>),
        typeof(EnumNameJsonConverter<LeaseRelease>),
        typeof(EnumNameJsonConverter<SubagentProfile>),
        typeof(EnumNameJsonConverter<VerificationStatus>),
        typeof(EnumNameJsonConverter<BudgetClass>),
        typeof(EnumNameJsonConverter<BudgetKind>),
    ])]
[JsonSerializable(typeof(EpochOpened))]
[JsonSerializable(typeof(EpochClosed))]
[JsonSerializable(typeof(RecoveryCompleted))]
[JsonSerializable(typeof(SessionCreated))]
[JsonSerializable(typeof(SessionSuspended))]
[JsonSerializable(typeof(SessionResumed))]
[JsonSerializable(typeof(SessionClosed))]
[JsonSerializable(typeof(SessionWorkspaceMutated))]
[JsonSerializable(typeof(SessionPolicyChanged))]
[JsonSerializable(typeof(SessionModeChanged))]
[JsonSerializable(typeof(OpProposed))]
[JsonSerializable(typeof(OpApprovalRequired))]
[JsonSerializable(typeof(OpAuthorized))]
[JsonSerializable(typeof(OpDenied))]
[JsonSerializable(typeof(OpExpired))]
[JsonSerializable(typeof(OpVoided))]
[JsonSerializable(typeof(OpStarted))]
[JsonSerializable(typeof(OpSucceeded))]
[JsonSerializable(typeof(OpFailed))]
[JsonSerializable(typeof(OpCancelled))]
[JsonSerializable(typeof(OpInterrupted))]
[JsonSerializable(typeof(OpEffectResolved))]
[JsonSerializable(typeof(ApprovalRequested))]
[JsonSerializable(typeof(ApprovalGranted))]
[JsonSerializable(typeof(ApprovalDenied))]
[JsonSerializable(typeof(ApprovalExpired))]
[JsonSerializable(typeof(ApprovalVoided))]
[JsonSerializable(typeof(ApprovalConsumed))]
[JsonSerializable(typeof(ApprovalControlRequested))]
[JsonSerializable(typeof(ApprovalControlConsumed))]
[JsonSerializable(typeof(TicketIssued))]
[JsonSerializable(typeof(TicketConsumed))]
[JsonSerializable(typeof(TicketVoided))]
[JsonSerializable(typeof(WorkspaceGranted))]
[JsonSerializable(typeof(WorkspaceRevoked))]
[JsonSerializable(typeof(SecretSet))]
[JsonSerializable(typeof(SecretDeleted))]
[JsonSerializable(typeof(ToolchainGranted))]
[JsonSerializable(typeof(ToolchainRevoked))]
[JsonSerializable(typeof(ContainmentLaunched))]
[JsonSerializable(typeof(ContainmentExited))]
[JsonSerializable(typeof(SessionImageCreated))]
[JsonSerializable(typeof(TurnStarted))]
[JsonSerializable(typeof(ContextCompiled))]
[JsonSerializable(typeof(TurnModelRequested))]
[JsonSerializable(typeof(TurnModelResponded))]
[JsonSerializable(typeof(TurnRetryScheduled))]
[JsonSerializable(typeof(TurnResponseDiscarded))]
[JsonSerializable(typeof(TurnEnded))]
[JsonSerializable(typeof(ModelUsageRecorded))]
[JsonSerializable(typeof(SessionTainted))]
[JsonSerializable(typeof(PolicyRuleAdded))]
[JsonSerializable(typeof(PolicyRuleRemoved))]
[JsonSerializable(typeof(PolicyModeChanged))]
[JsonSerializable(typeof(PolicyHelloChanged))]
[JsonSerializable(typeof(McpServerRegistered))]
[JsonSerializable(typeof(McpServerDrifted))]
[JsonSerializable(typeof(McpToolApproved))]
[JsonSerializable(typeof(McpToolDrifted))]
[JsonSerializable(typeof(McpCalled))]
[JsonSerializable(typeof(ArtifactRecorded))]
[JsonSerializable(typeof(ContextRecorded))]
[JsonSerializable(typeof(ContextMigrated))]
[JsonSerializable(typeof(ContextCalibrated))]
[JsonSerializable(typeof(ContextCalibrationSeeded))]
[JsonSerializable(typeof(ContextReduced))]
[JsonSerializable(typeof(ContextRebased))]
[JsonSerializable(typeof(EgressRequested))]
[JsonSerializable(typeof(EgressDenied))]
[JsonSerializable(typeof(EgressCompleted))]
[JsonSerializable(typeof(EgressFailed))]
[JsonSerializable(typeof(PolicyEgressAdded))]
[JsonSerializable(typeof(PolicyEgressRemoved))]
[JsonSerializable(typeof(GoalStarted))]
[JsonSerializable(typeof(GoalPlanSubmitted))]
[JsonSerializable(typeof(PlanAccepted))]
[JsonSerializable(typeof(PlanRejected))]
[JsonSerializable(typeof(GoalVerifying))]
[JsonSerializable(typeof(GoalExecuting))]
[JsonSerializable(typeof(GoalCommitting))]
[JsonSerializable(typeof(GoalCompleted))]
[JsonSerializable(typeof(GoalReviewRequired))]
[JsonSerializable(typeof(GoalCommitRejected))]
[JsonSerializable(typeof(GoalStalled))]
[JsonSerializable(typeof(GoalResumed))]
[JsonSerializable(typeof(GoalPaused))]
[JsonSerializable(typeof(SkillLoaded))]
[JsonSerializable(typeof(SkillSuggested))]
[JsonSerializable(typeof(GoalReviewAccepted))]
[JsonSerializable(typeof(GoalReviewReturned))]
[JsonSerializable(typeof(GoalAbandoned))]
[JsonSerializable(typeof(PlanDrafted))]
[JsonSerializable(typeof(PlanRevised))]
[JsonSerializable(typeof(PlanStepChecked))]
[JsonSerializable(typeof(TaskAdded))]
[JsonSerializable(typeof(TaskUpdated))]
[JsonSerializable(typeof(TaskResolved))]
[JsonSerializable(typeof(TaskSuperseded))]
[JsonSerializable(typeof(TaskFocusSet))]
[JsonSerializable(typeof(TodoAdded))]
[JsonSerializable(typeof(TodoUpdated))]
[JsonSerializable(typeof(MemoryWritten))]
[JsonSerializable(typeof(EpisodeOpened))]
[JsonSerializable(typeof(EpisodeClosed))]
[JsonSerializable(typeof(LeaseGranted))]
[JsonSerializable(typeof(LeaseReleased))]
[JsonSerializable(typeof(SubagentSpawned))]
[JsonSerializable(typeof(SubagentRunning))]
[JsonSerializable(typeof(SubagentCheckpointed))]
[JsonSerializable(typeof(SubagentCompleted))]
[JsonSerializable(typeof(SubagentFailed))]
[JsonSerializable(typeof(SubagentCancelled))]
[JsonSerializable(typeof(SubagentSuspended))]
[JsonSerializable(typeof(JobIntent))]
[JsonSerializable(typeof(JobRunning))]
[JsonSerializable(typeof(JobExited))]
[JsonSerializable(typeof(JobUnknown))]
[JsonSerializable(typeof(VerificationRecorded))]
[JsonSerializable(typeof(TestResults))]
[JsonSerializable(typeof(StrengthResults))]
[JsonSerializable(typeof(ReviewResults))]
[JsonSerializable(typeof(BudgetReserved))]
[JsonSerializable(typeof(BudgetSettled))]
[JsonSerializable(typeof(BudgetUnresolved))]
[JsonSerializable(typeof(BudgetReviewed))]
[JsonSerializable(typeof(CompactionReserved))]
[JsonSerializable(typeof(CompactionActivated))]
[JsonSerializable(typeof(CompactionAbandoned))]
[JsonSerializable(typeof(GuardObserved))]
[JsonSerializable(typeof(GuardBlocked))]
[JsonSerializable(typeof(GuardCleared))]
[JsonSerializable(typeof(UndoCompleted))]
[JsonSerializable(typeof(UndoNotApplied))]
[JsonSerializable(typeof(OfferMade))]
[JsonSerializable(typeof(OfferAnswered))]
internal sealed partial class JournalJsonContext : JsonSerializerContext;
