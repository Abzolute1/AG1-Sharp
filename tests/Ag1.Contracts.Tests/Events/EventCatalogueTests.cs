using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Events;

/// <summary>The journal registry must match the public event catalogue, schema and permitted streams.</summary>
public sealed class EventCatalogueTests
{
    /// <summary>The catalogue of design spec P1.4 item 6, transcribed.</summary>
    private static readonly string[] JournalTypes = ["journal.epoch_opened", "journal.epoch_closed", "journal.recovery_completed"];

    private static readonly string[] SessionTypes =
    [
        "session.created", "session.suspended", "session.resumed", "session.closed", "session.workspace_mutated",
        "session.policy_changed", "op.proposed", "op.approval_required", "op.authorized", "op.denied", "op.expired",
        "op.voided", "op.started", "op.succeeded", "op.failed", "op.cancelled", "op.interrupted", "op.effect_resolved",
        "approval.requested", "approval.granted", "approval.denied", "approval.expired", "approval.voided",
        "approval.consumed", "approval.control_requested", "approval.control_consumed", "ticket.issued", "ticket.consumed", "ticket.voided",
    ];

    /// <summary>The host-control approval events of plan revisions 23 and 24, on policy and workspace streams, and on session streams for the owner decisions of schema 6.</summary>
    private static readonly string[] ControlApprovalTypes = ["approval.control_requested", "approval.control_consumed"];

    /// <summary>The approval events that also apply to a host-control approval, on policy and workspace streams (revision 24).</summary>
    private static readonly string[] SharedApprovalTypes = ["approval.granted", "approval.denied", "approval.expired", "approval.voided"];

    /// <summary>The workspace-stream events of design spec P2.4 contract 8, transcribed.</summary>
    private static readonly string[] WorkspaceTypes =
    [
        "workspace.granted", "workspace.revoked", "toolchain.granted", "toolchain.revoked", "containment.launched",
        "containment.exited",
    ];

    /// <summary>The turn and taint events of design spec P3.4 contract 11, transcribed. They belong on a session stream.</summary>
    private static readonly string[] TurnTypes =
    [
        "turn.started", "context.compiled", "turn.model_requested", "turn.model_responded", "turn.ended", "session.tainted",
    ];

    /// <summary>The policy-stream events of design spec P3.4 contract 11, transcribed.</summary>
    private static readonly string[] PolicyTypes = ["policy.rule_added", "policy.rule_removed", "policy.mode_changed"];

    /// <summary>The session-stream events of design spec P4.4 contract 19, as far as they exist, transcribed.</summary>
    private static readonly string[] CognitionTypes = ["artifact.recorded", "context.recorded", "context.migrated", "context.reduced", "context.rebased"];

    /// <summary>The session-stream events of Host-mediated egress (design spec §7.6, plan revisions 7 and 8), transcribed.</summary>
    private static readonly string[] EgressTypes = ["egress.requested", "egress.denied", "egress.completed", "egress.failed"];

    /// <summary>The policy-stream events of the egress list (plan revision 8), transcribed.</summary>
    private static readonly string[] PolicyEgressTypes = ["policy.egress_added", "policy.egress_removed"];

    /// <summary>The retry of a model request (P5.4 contract 9, plan revision 64), new event types in schema 7 under ADR-14.</summary>
    private static readonly string[] RetryTypes = ["turn.retry_scheduled", "turn.response_discarded"];

    /// <summary>The token-estimate calibration (P5.4 contract 10, plan revision 65), new event types in schema 7 under ADR-14.</summary>
    private static readonly string[] CalibrationTypes = ["context.calibrated", "context.calibration_seeded"];

    /// <summary>The vault's record of journal schema 8 (P6.4 contract 5, plan revision 90, C35), on the journal stream.</summary>
    private static readonly string[] VaultTypes = ["secret.set", "secret.deleted"];

    /// <summary>Windows Hello of journal schema 8 (P6.4 contract 6, plan revision 92, C36), on the policy stream.</summary>
    private static readonly string[] HelloTypes = ["policy.hello_changed"];

    /// <summary>MCP servers and their tools of journal schema 9 (P7.4 contract 10, plan revision 109, C8), on the policy stream.</summary>
    private static readonly string[] McpTypes = ["mcp.server_registered", "mcp.server_drifted", "mcp.tool_approved", "mcp.tool_drifted"];

    /// <summary>The session-stream event of P7 step 5 (plan revision 112, C11).</summary>
    private static readonly string[] McpSessionTypes = ["mcp.called"];

    /// <summary>The cost meter of journal schema 11 (2026-12-03), on the session stream.</summary>
    private static readonly string[] UsageTypes = ["turn.model_usage"];

    /// <summary>A session's access level changing while it lives (2026-12-03), journal schema 12.</summary>
    private static readonly string[] AccessTypes = ["session.mode_changed"];

    /// <summary>A goal paused by the owner (the owner, 2026-12-05, row D-P8-115), journal schema 13.</summary>
    private static readonly string[] PauseTypes = ["goal.paused"];

    /// <summary>The decision card (the owner, 2026-12-10): replies offered for a question that ended a turn, and the answer to them.</summary>
    private static readonly string[] OfferTypes = ["offer.made", "offer.answered"];

    /// <summary>The session-stream events of journal schema 6 (P4.4 contract 19, plan revision 35, D1 to D13), transcribed.</summary>
    private static readonly string[] SchemaSixTypes =
    [
        "goal.started", "goal.plan_submitted", "plan.accepted", "plan.rejected", "goal.verifying", "goal.executing", "goal.committing",
        "goal.completed", "goal.review_required", "goal.commit_rejected", "goal.stalled", "goal.resumed", "goal.review_accepted",
        "goal.review_returned", "goal.abandoned", "plan.drafted", "plan.revised", "plan.step_checked", "task.added", "task.updated", "task.resolved", "task.superseded", "task.focus_set",
        "todo.added", "todo.updated", "memory.written", "episode.opened", "episode.closed", "lease.granted", "lease.released",
        "subagent.spawned", "subagent.running", "subagent.checkpointed", "subagent.completed", "subagent.failed", "subagent.cancelled",
        "subagent.suspended", "job.intent", "job.running", "job.exited", "job.unknown", "verify.recorded", "budget.reserved",
        "budget.settled", "budget.unresolved", "budget.reviewed", "compaction.reserved", "compaction.activated", "compaction.abandoned",
        "guard.observed", "guard.blocked", "guard.cleared", "undo.completed", "undo.not_applied",
    ];

    [Fact]
    public void The_registry_holds_exactly_the_current_catalogue()
    {
        Assert.Equal(
            JournalTypes.Concat(SessionTypes).Concat(WorkspaceTypes).Concat(TurnTypes).Concat(PolicyTypes).Concat(CognitionTypes).Concat(EgressTypes).Concat(PolicyEgressTypes).Concat(SchemaSixTypes).Concat(RetryTypes).Concat(CalibrationTypes).Concat(VaultTypes).Concat(HelloTypes).Concat(McpTypes).Concat(McpSessionTypes).Concat(UsageTypes).Concat(AccessTypes).Concat(PauseTypes).Concat(OfferTypes).Concat(SkillSamples.Types).Append("session.image_created"),
            EventRegistry.All.Select(static d => d.Type),
            StringComparer.Ordinal);
        Assert.Equal(130 + SkillSamples.Types.Count, EventRegistry.All.Count);
        Assert.All(EventRegistry.All, static d => Assert.Equal(1, d.SchemaVersion));
        Assert.Equal(20, EventRegistry.JournalSchemaVersion);
        Assert.All(EventRegistry.All, d => Assert.Equal(ExpectedStream(d.Type), d.Stream));
        Assert.All(EventRegistry.All, d => Assert.Equal(ExpectedStreams(d.Type), d.Streams));
        Assert.Equal(EventRegistry.All.Count, EventRegistry.All.Select(static d => d.PayloadType).Distinct().Count());
    }

    private static StreamKind[] ExpectedStreams(string type) =>
        ControlApprovalTypes.Contains(type, StringComparer.Ordinal) ? [StreamKind.Policy, StreamKind.Workspace, StreamKind.Session]
        : SharedApprovalTypes.Contains(type, StringComparer.Ordinal) ? [StreamKind.Session, StreamKind.Policy, StreamKind.Workspace]
        : string.Equals(type, "memory.written", StringComparison.Ordinal) ? [StreamKind.Session, StreamKind.Policy] // schema 18: the owner's own write
        : [ExpectedStream(type)];

    private static StreamKind ExpectedStream(string type) =>
        ControlApprovalTypes.Contains(type, StringComparer.Ordinal) ? StreamKind.Policy
        : JournalTypes.Contains(type, StringComparer.Ordinal) || VaultTypes.Contains(type, StringComparer.Ordinal) ? StreamKind.Journal
        : WorkspaceTypes.Contains(type, StringComparer.Ordinal) ? StreamKind.Workspace
        : PolicyTypes.Contains(type, StringComparer.Ordinal) || PolicyEgressTypes.Contains(type, StringComparer.Ordinal) || HelloTypes.Contains(type, StringComparer.Ordinal) || McpTypes.Contains(type, StringComparer.Ordinal) ? StreamKind.Policy
        : StreamKind.Session;
}
