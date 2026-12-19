using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Ag1.Contracts.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

/// <summary>
/// The event registry: type name ↔ payload record ↔ schema version (design spec P1.4 item 6). An unknown type,
/// or a schema version newer than this build knows, is rejected on write and fails verification on read; it is
/// never skipped.
/// </summary>
public static class EventRegistry
{
    private static readonly EventDescriptor[] Descriptors =
    [
        Describe(EventTypes.JournalEpochOpened, StreamKind.Journal, JournalJsonContext.Default.EpochOpened),
        Describe(EventTypes.JournalEpochClosed, StreamKind.Journal, JournalJsonContext.Default.EpochClosed),
        Describe(EventTypes.JournalRecoveryCompleted, StreamKind.Journal, JournalJsonContext.Default.RecoveryCompleted),
        Describe(EventTypes.SessionCreated, StreamKind.Session, JournalJsonContext.Default.SessionCreated),
        Describe(EventTypes.SessionSuspended, StreamKind.Session, JournalJsonContext.Default.SessionSuspended),
        Describe(EventTypes.SessionResumed, StreamKind.Session, JournalJsonContext.Default.SessionResumed),
        Describe(EventTypes.SessionClosed, StreamKind.Session, JournalJsonContext.Default.SessionClosed),
        Describe(EventTypes.SessionWorkspaceMutated, StreamKind.Session, JournalJsonContext.Default.SessionWorkspaceMutated),
        Describe(EventTypes.SessionPolicyChanged, StreamKind.Session, JournalJsonContext.Default.SessionPolicyChanged),
        Describe(EventTypes.OpProposed, StreamKind.Session, JournalJsonContext.Default.OpProposed),
        Describe(EventTypes.OpApprovalRequired, StreamKind.Session, JournalJsonContext.Default.OpApprovalRequired),
        Describe(EventTypes.OpAuthorized, StreamKind.Session, JournalJsonContext.Default.OpAuthorized),
        Describe(EventTypes.OpDenied, StreamKind.Session, JournalJsonContext.Default.OpDenied),
        Describe(EventTypes.OpExpired, StreamKind.Session, JournalJsonContext.Default.OpExpired),
        Describe(EventTypes.OpVoided, StreamKind.Session, JournalJsonContext.Default.OpVoided),
        Describe(EventTypes.OpStarted, StreamKind.Session, JournalJsonContext.Default.OpStarted),
        Describe(EventTypes.OpSucceeded, StreamKind.Session, JournalJsonContext.Default.OpSucceeded),
        Describe(EventTypes.OpFailed, StreamKind.Session, JournalJsonContext.Default.OpFailed),
        Describe(EventTypes.OpCancelled, StreamKind.Session, JournalJsonContext.Default.OpCancelled),
        Describe(EventTypes.OpInterrupted, StreamKind.Session, JournalJsonContext.Default.OpInterrupted),
        Describe(EventTypes.OpEffectResolved, StreamKind.Session, JournalJsonContext.Default.OpEffectResolved),
        Describe(EventTypes.ApprovalRequested, StreamKind.Session, JournalJsonContext.Default.ApprovalRequested),
        Describe(EventTypes.ApprovalGranted, StreamKind.Session, JournalJsonContext.Default.ApprovalGranted, StreamKind.Policy, StreamKind.Workspace),
        Describe(EventTypes.ApprovalDenied, StreamKind.Session, JournalJsonContext.Default.ApprovalDenied, StreamKind.Policy, StreamKind.Workspace),
        Describe(EventTypes.ApprovalExpired, StreamKind.Session, JournalJsonContext.Default.ApprovalExpired, StreamKind.Policy, StreamKind.Workspace),
        Describe(EventTypes.ApprovalVoided, StreamKind.Session, JournalJsonContext.Default.ApprovalVoided, StreamKind.Policy, StreamKind.Workspace),
        Describe(EventTypes.ApprovalConsumed, StreamKind.Session, JournalJsonContext.Default.ApprovalConsumed),
        Describe(EventTypes.ApprovalControlRequested, StreamKind.Policy, JournalJsonContext.Default.ApprovalControlRequested, StreamKind.Workspace, StreamKind.Session),
        Describe(EventTypes.ApprovalControlConsumed, StreamKind.Policy, JournalJsonContext.Default.ApprovalControlConsumed, StreamKind.Workspace, StreamKind.Session),
        Describe(EventTypes.TicketIssued, StreamKind.Session, JournalJsonContext.Default.TicketIssued),
        Describe(EventTypes.TicketConsumed, StreamKind.Session, JournalJsonContext.Default.TicketConsumed),
        Describe(EventTypes.TicketVoided, StreamKind.Session, JournalJsonContext.Default.TicketVoided),
        Describe(EventTypes.WorkspaceGranted, StreamKind.Workspace, JournalJsonContext.Default.WorkspaceGranted),
        Describe(EventTypes.WorkspaceRevoked, StreamKind.Workspace, JournalJsonContext.Default.WorkspaceRevoked),
        Describe(EventTypes.ToolchainGranted, StreamKind.Workspace, JournalJsonContext.Default.ToolchainGranted),
        Describe(EventTypes.ToolchainRevoked, StreamKind.Workspace, JournalJsonContext.Default.ToolchainRevoked),
        Describe(EventTypes.ContainmentLaunched, StreamKind.Workspace, JournalJsonContext.Default.ContainmentLaunched),
        Describe(EventTypes.ContainmentExited, StreamKind.Workspace, JournalJsonContext.Default.ContainmentExited),
        Describe(EventTypes.TurnStarted, StreamKind.Session, JournalJsonContext.Default.TurnStarted),
        Describe(EventTypes.ContextCompiled, StreamKind.Session, JournalJsonContext.Default.ContextCompiled),
        Describe(EventTypes.TurnModelRequested, StreamKind.Session, JournalJsonContext.Default.TurnModelRequested),
        Describe(EventTypes.TurnModelResponded, StreamKind.Session, JournalJsonContext.Default.TurnModelResponded),
        Describe(EventTypes.TurnEnded, StreamKind.Session, JournalJsonContext.Default.TurnEnded),
        Describe(EventTypes.SessionTainted, StreamKind.Session, JournalJsonContext.Default.SessionTainted),
        Describe(EventTypes.PolicyRuleAdded, StreamKind.Policy, JournalJsonContext.Default.PolicyRuleAdded),
        Describe(EventTypes.PolicyRuleRemoved, StreamKind.Policy, JournalJsonContext.Default.PolicyRuleRemoved),
        Describe(EventTypes.PolicyModeChanged, StreamKind.Policy, JournalJsonContext.Default.PolicyModeChanged),
        Describe(EventTypes.ArtifactRecorded, StreamKind.Session, JournalJsonContext.Default.ArtifactRecorded),
        Describe(EventTypes.ContextRecorded, StreamKind.Session, JournalJsonContext.Default.ContextRecorded),
        Describe(EventTypes.ContextMigrated, StreamKind.Session, JournalJsonContext.Default.ContextMigrated),
        Describe(EventTypes.ContextReduced, StreamKind.Session, JournalJsonContext.Default.ContextReduced),
        Describe(EventTypes.ContextRebased, StreamKind.Session, JournalJsonContext.Default.ContextRebased),
        Describe(EventTypes.EgressRequested, StreamKind.Session, JournalJsonContext.Default.EgressRequested),
        Describe(EventTypes.EgressDenied, StreamKind.Session, JournalJsonContext.Default.EgressDenied),
        Describe(EventTypes.EgressCompleted, StreamKind.Session, JournalJsonContext.Default.EgressCompleted),
        Describe(EventTypes.EgressFailed, StreamKind.Session, JournalJsonContext.Default.EgressFailed),
        Describe(EventTypes.PolicyEgressAdded, StreamKind.Policy, JournalJsonContext.Default.PolicyEgressAdded),
        Describe(EventTypes.PolicyEgressRemoved, StreamKind.Policy, JournalJsonContext.Default.PolicyEgressRemoved),
        Describe(EventTypes.GoalStarted, StreamKind.Session, JournalJsonContext.Default.GoalStarted),
        Describe(EventTypes.GoalPlanSubmitted, StreamKind.Session, JournalJsonContext.Default.GoalPlanSubmitted),
        Describe(EventTypes.PlanAccepted, StreamKind.Session, JournalJsonContext.Default.PlanAccepted),
        Describe(EventTypes.PlanRejected, StreamKind.Session, JournalJsonContext.Default.PlanRejected),
        Describe(EventTypes.GoalVerifying, StreamKind.Session, JournalJsonContext.Default.GoalVerifying),
        Describe(EventTypes.GoalExecuting, StreamKind.Session, JournalJsonContext.Default.GoalExecuting),
        Describe(EventTypes.GoalCommitting, StreamKind.Session, JournalJsonContext.Default.GoalCommitting),
        Describe(EventTypes.GoalCompleted, StreamKind.Session, JournalJsonContext.Default.GoalCompleted),
        Describe(EventTypes.GoalReviewRequired, StreamKind.Session, JournalJsonContext.Default.GoalReviewRequired),
        Describe(EventTypes.GoalCommitRejected, StreamKind.Session, JournalJsonContext.Default.GoalCommitRejected),
        Describe(EventTypes.GoalStalled, StreamKind.Session, JournalJsonContext.Default.GoalStalled),
        Describe(EventTypes.GoalResumed, StreamKind.Session, JournalJsonContext.Default.GoalResumed),
        Describe(EventTypes.GoalReviewAccepted, StreamKind.Session, JournalJsonContext.Default.GoalReviewAccepted),
        Describe(EventTypes.GoalReviewReturned, StreamKind.Session, JournalJsonContext.Default.GoalReviewReturned),
        Describe(EventTypes.GoalAbandoned, StreamKind.Session, JournalJsonContext.Default.GoalAbandoned),
        Describe(EventTypes.PlanDrafted, StreamKind.Session, JournalJsonContext.Default.PlanDrafted),
        Describe(EventTypes.PlanRevised, StreamKind.Session, JournalJsonContext.Default.PlanRevised),
        Describe(EventTypes.PlanStepChecked, StreamKind.Session, JournalJsonContext.Default.PlanStepChecked),
        Describe(EventTypes.TaskAdded, StreamKind.Session, JournalJsonContext.Default.TaskAdded),
        Describe(EventTypes.TaskUpdated, StreamKind.Session, JournalJsonContext.Default.TaskUpdated),
        Describe(EventTypes.TaskResolved, StreamKind.Session, JournalJsonContext.Default.TaskResolved),
        Describe(EventTypes.TaskSuperseded, StreamKind.Session, JournalJsonContext.Default.TaskSuperseded),
        Describe(EventTypes.TaskFocusSet, StreamKind.Session, JournalJsonContext.Default.TaskFocusSet),
        Describe(EventTypes.TodoAdded, StreamKind.Session, JournalJsonContext.Default.TodoAdded),
        Describe(EventTypes.TodoUpdated, StreamKind.Session, JournalJsonContext.Default.TodoUpdated),
        // Journal schema 18 (owner memory of 2026-12-12): the owner's own write of a memory document is on the policy stream.
        Describe(EventTypes.MemoryWritten, StreamKind.Session, JournalJsonContext.Default.MemoryWritten, StreamKind.Policy),
        Describe(EventTypes.EpisodeOpened, StreamKind.Session, JournalJsonContext.Default.EpisodeOpened),
        Describe(EventTypes.EpisodeClosed, StreamKind.Session, JournalJsonContext.Default.EpisodeClosed),
        Describe(EventTypes.LeaseGranted, StreamKind.Session, JournalJsonContext.Default.LeaseGranted),
        Describe(EventTypes.LeaseReleased, StreamKind.Session, JournalJsonContext.Default.LeaseReleased),
        Describe(EventTypes.SubagentSpawned, StreamKind.Session, JournalJsonContext.Default.SubagentSpawned),
        Describe(EventTypes.SubagentRunning, StreamKind.Session, JournalJsonContext.Default.SubagentRunning),
        Describe(EventTypes.SubagentCheckpointed, StreamKind.Session, JournalJsonContext.Default.SubagentCheckpointed),
        Describe(EventTypes.SubagentCompleted, StreamKind.Session, JournalJsonContext.Default.SubagentCompleted),
        Describe(EventTypes.SubagentFailed, StreamKind.Session, JournalJsonContext.Default.SubagentFailed),
        Describe(EventTypes.SubagentCancelled, StreamKind.Session, JournalJsonContext.Default.SubagentCancelled),
        Describe(EventTypes.SubagentSuspended, StreamKind.Session, JournalJsonContext.Default.SubagentSuspended),
        Describe(EventTypes.JobIntent, StreamKind.Session, JournalJsonContext.Default.JobIntent),
        Describe(EventTypes.JobRunning, StreamKind.Session, JournalJsonContext.Default.JobRunning),
        Describe(EventTypes.JobExited, StreamKind.Session, JournalJsonContext.Default.JobExited),
        Describe(EventTypes.JobUnknown, StreamKind.Session, JournalJsonContext.Default.JobUnknown),
        Describe(EventTypes.VerifyRecorded, StreamKind.Session, JournalJsonContext.Default.VerificationRecorded),
        Describe(EventTypes.BudgetReserved, StreamKind.Session, JournalJsonContext.Default.BudgetReserved),
        Describe(EventTypes.BudgetSettled, StreamKind.Session, JournalJsonContext.Default.BudgetSettled),
        Describe(EventTypes.BudgetUnresolved, StreamKind.Session, JournalJsonContext.Default.BudgetUnresolved),
        Describe(EventTypes.BudgetReviewed, StreamKind.Session, JournalJsonContext.Default.BudgetReviewed),
        Describe(EventTypes.CompactionReserved, StreamKind.Session, JournalJsonContext.Default.CompactionReserved),
        Describe(EventTypes.CompactionActivated, StreamKind.Session, JournalJsonContext.Default.CompactionActivated),
        Describe(EventTypes.CompactionAbandoned, StreamKind.Session, JournalJsonContext.Default.CompactionAbandoned),
        Describe(EventTypes.GuardObserved, StreamKind.Session, JournalJsonContext.Default.GuardObserved),
        Describe(EventTypes.GuardBlocked, StreamKind.Session, JournalJsonContext.Default.GuardBlocked),
        Describe(EventTypes.GuardCleared, StreamKind.Session, JournalJsonContext.Default.GuardCleared),
        Describe(EventTypes.UndoCompleted, StreamKind.Session, JournalJsonContext.Default.UndoCompleted),
        Describe(EventTypes.UndoNotApplied, StreamKind.Session, JournalJsonContext.Default.UndoNotApplied),

        // P5's retry of a model request (contract 9; plan revision 64): new event types under ADR-14, in schema 7.
        Describe(EventTypes.TurnRetryScheduled, StreamKind.Session, JournalJsonContext.Default.TurnRetryScheduled),
        Describe(EventTypes.TurnResponseDiscarded, StreamKind.Session, JournalJsonContext.Default.TurnResponseDiscarded),

        // P5's token-estimate calibration (contract 10; plan revision 65): new event types under ADR-14, in schema 7.
        Describe(EventTypes.ContextCalibrated, StreamKind.Session, JournalJsonContext.Default.ContextCalibrated),
        Describe(EventTypes.ContextCalibrationSeeded, StreamKind.Session, JournalJsonContext.Default.ContextCalibrationSeeded),

        // Journal schema 8: the vault's record, on the journal's own stream (plan revision 90, C35).
        Describe(EventTypes.SecretSet, StreamKind.Journal, JournalJsonContext.Default.SecretSet),
        Describe(EventTypes.SecretDeleted, StreamKind.Journal, JournalJsonContext.Default.SecretDeleted),

        // Journal schema 8: Windows Hello on the policy stream (plan revision 92, C36).
        Describe(EventTypes.PolicyHelloChanged, StreamKind.Policy, JournalJsonContext.Default.PolicyHelloChanged),

        // Journal schema 9: MCP servers and their tools, on the policy stream (plan revision 109, design notes C8).
        Describe(EventTypes.McpServerRegistered, StreamKind.Policy, JournalJsonContext.Default.McpServerRegistered),
        Describe(EventTypes.McpServerDrifted, StreamKind.Policy, JournalJsonContext.Default.McpServerDrifted),
        Describe(EventTypes.McpToolApproved, StreamKind.Policy, JournalJsonContext.Default.McpToolApproved),
        Describe(EventTypes.McpToolDrifted, StreamKind.Policy, JournalJsonContext.Default.McpToolDrifted),
        Describe(EventTypes.McpCalled, StreamKind.Session, JournalJsonContext.Default.McpCalled),

        // Journal schema 11: what each model request used and cost (the cost meter of 2026-12-03).
        Describe(EventTypes.ModelUsageRecorded, StreamKind.Session, JournalJsonContext.Default.ModelUsageRecorded),

        // Journal schema 12: a session's access level changed (2026-12-03), with the sessions table's column for the new levels.
        Describe(EventTypes.SessionModeChanged, StreamKind.Session, JournalJsonContext.Default.SessionModeChanged),

        // Journal schema 13: the owner pauses a goal, and goal.resumed may carry its new limits (row D-P8-115); no table changes.
        Describe(EventTypes.GoalPaused, StreamKind.Session, JournalJsonContext.Default.GoalPaused),

        // The decision card of 2026-12-10: new types under ADR-14 that change no table; a journal without them reads as before.
        Describe(EventTypes.OfferMade, StreamKind.Session, JournalJsonContext.Default.OfferMade),
        Describe(EventTypes.OfferAnswered, StreamKind.Session, JournalJsonContext.Default.OfferAnswered),
        // Journal schema 16: what a session was given of the owner's skills (2026-12-10); no table changes.
        Describe(EventTypes.SkillLoaded, StreamKind.Session, JournalJsonContext.Default.SkillLoaded),
        Describe(EventTypes.SkillSuggested, StreamKind.Session, JournalJsonContext.Default.SkillSuggested),
        Describe(EventTypes.SessionImageCreated, StreamKind.Session, JournalJsonContext.Default.SessionImageCreated),
    ];

    private static readonly FrozenDictionary<string, EventDescriptor> ByType =
        Descriptors.ToFrozenDictionary(static d => d.Type, StringComparer.Ordinal);

    private static readonly FrozenDictionary<Type, EventDescriptor> ByPayloadType =
        Descriptors.ToFrozenDictionary(static d => d.PayloadType);

    /// <summary>
    /// The journal schema version that knows every event registered here. Version 14 (row D-P8-124) adds no event: <c>subagent.spawned</c>
    /// may carry no limit, the largest value of each limit's type, which the <c>subagents</c> table holds in a column of its own. Version 15
    /// (2026-12-10, the rigorous goal) adds no event either: <c>verify.recorded</c> may be of the kind <c>Strength</c> and carry what it
    /// measured, which the receipts table admits and holds, and <c>goal.started</c> may say that its goal is rigorous. Version 16
    /// (2026-12-10, plan first) adds a plan's drafts, revisions and step checks, a goal's specification files and its acceptance of a plan
    /// by rule.
    /// Version 17 (skills of 2026-12-10, <c>SchemaVersionSeventeen</c>) adds the skills' events and no table. Version 18 (owner memory of
    /// 2026-12-12, <c>SchemaVersionEighteen</c>) adds no event and no table: <c>memory.written</c> may be the owner's own write, on the policy
    /// stream with no operation, and may remove entries.
    /// Version 19 admits the optional source on <c>turn.model_usage</c> for summaries, interrupted attempts and decision suggestions.
    /// Version 20 records image replies in the session stream without adding them to the text model history.
    /// </summary>
    public const int JournalSchemaVersion = 20;

    /// <summary>Every registered event, in catalogue order.</summary>
    public static IReadOnlyList<EventDescriptor> All => Descriptors;

    /// <summary>Looks up an event type by name.</summary>
    public static bool TryFind(string type, [NotNullWhen(true)] out EventDescriptor? descriptor) =>
        ByType.TryGetValue(type, out descriptor);

    /// <summary>Returns the descriptor of a payload's record type.</summary>
    public static EventDescriptor DescriptorOf(EventPayload payload) => ByPayloadType[payload.GetType()];

    /// <summary>Serialises <paramref name="payload"/> to its canonical bytes.</summary>
    public static byte[] Encode(EventPayload payload) =>
        CanonicalJson.Canonicalize(JsonSerializer.SerializeToUtf8Bytes(payload, DescriptorOf(payload).TypeInfo));

    /// <summary>Builds the event the journal writer accepts for <paramref name="payload"/>.</summary>
    public static NewEvent CreateEvent(EventId id, EventPayload payload)
    {
        EventDescriptor descriptor = DescriptorOf(payload);
        return new NewEvent(id, descriptor.Type, descriptor.SchemaVersion, Encode(payload));
    }

    /// <summary>
    /// Validates and decodes stored or offered payload bytes. The bytes must be canonical, must decode into the
    /// registered record, and must equal that record's own encoding, so each payload has one representation.
    /// </summary>
    /// <exception cref="JournalException">
    /// <see cref="ErrorCodes.UnknownEventType"/>, <see cref="ErrorCodes.JournalSchemaTooNew"/>,
    /// <see cref="ErrorCodes.PayloadNotCanonical"/> or <see cref="ErrorCodes.PayloadInvalid"/>.
    /// </exception>
    public static EventPayload Decode(string type, int schemaVersion, ReadOnlySpan<byte> payload)
    {
        if (!ByType.TryGetValue(type, out EventDescriptor? descriptor))
        {
            throw new JournalException(ErrorCodes.UnknownEventType, $"'{type}' is not a registered event type.");
        }

        if (schemaVersion > descriptor.SchemaVersion)
        {
            throw new JournalException(
                ErrorCodes.JournalSchemaTooNew,
                $"'{type}' has schema version {schemaVersion}; this build reads up to {descriptor.SchemaVersion}.");
        }

        if (schemaVersion != descriptor.SchemaVersion)
        {
            throw new JournalException(ErrorCodes.PayloadInvalid, $"'{type}' has no schema version {schemaVersion}.");
        }

        if (!CanonicalJson.IsCanonical(payload))
        {
            throw new JournalException(ErrorCodes.PayloadNotCanonical, $"The payload of '{type}' is not canonical JSON.");
        }

        EventPayload decoded = Deserialize(descriptor, payload);
        if (!payload.SequenceEqual(Encode(decoded)))
        {
            throw new JournalException(ErrorCodes.PayloadNotCanonical, $"The payload of '{type}' is not in its normal form.");
        }

        return decoded;
    }

    private static EventPayload Deserialize(EventDescriptor descriptor, ReadOnlySpan<byte> payload)
    {
        try
        {
            return JsonSerializer.Deserialize(payload, descriptor.TypeInfo) as EventPayload
                ?? throw new JournalException(ErrorCodes.PayloadInvalid, $"The payload of '{descriptor.Type}' is null.");
        }
        catch (JsonException error)
        {
            throw new JournalException(ErrorCodes.PayloadInvalid, $"The payload of '{descriptor.Type}' does not match its schema.", error);
        }
    }

    /// <summary>One row of the registry; a type in <see cref="EventTypes.ReservedFamily"/> is refused.</summary>
    internal static EventDescriptor Describe(string type, StreamKind stream, JsonTypeInfo typeInfo, params StreamKind[] alsoOn) =>
        type.StartsWith(EventTypes.ReservedFamily, StringComparison.Ordinal)
            ? throw new InvalidOperationException($"'{type}' is in the reserved family '{EventTypes.ReservedFamily}', which is never registered.")
            : new(type, schemaVersion: 1, [stream, .. alsoOn], typeInfo);
}
