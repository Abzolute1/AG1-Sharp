using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules of subagents (design spec P4.4 contract 14, §7.3.5 subagent; plan revision 35,
/// design notes D8). A child is created by its parent's started <c>task</c> operation and runs as
/// a session of its own, created on its own stream after it is spawned; a child spawns no child; a parent runs at most
/// sixteen children at once; a child checkpoints within its turn limit, with references that resolve in its own session,
/// and its result is an artifact of its own session. Recovery suspends a child that was running in an earlier epoch;
/// a suspended child runs again only as a new run.
/// </summary>
internal static class SubagentRules
{
    /// <summary>
    /// The most children of one parent that run at once: the highest agents limit an owner can set (parallel subagents of
    /// 2026-12-03; it was 4 while a parent ran one child at a time). The Kernel admits no more than the session's limit.
    /// </summary>
    public const int MaxRunning = 16;

    /// <summary>The most paths an implement child claims.</summary>
    public const int MaxClaims = 32;

    /// <summary>The longest claimed path, in UTF-16 units.</summary>
    public const int MaxClaimLength = 260;

    /// <summary>The highest work item of an Ultra plan.</summary>
    public const int MaxItem = 64;

    /// <summary>The most turns a child may be given, when it is given a limit (row D-P8-124: none is <see cref="SubagentLimits.NoLimitCount"/>).</summary>
    public const int MaxTurns = 25;

    /// <summary>The longest summary of a checkpoint or a result, in UTF-16 units.</summary>
    public const int MaxSummary = 2_000;

    /// <summary>The most references one checkpoint cites.</summary>
    public const int MaxReferences = 20;

    /// <summary>The tool whose operation creates a child.</summary>
    public const string TaskTool = "task";

    /// <summary>The tool whose operation creates a reviewer (2026-12-10).</summary>
    public const string CheckTool = "check";

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        switch (payload)
        {
            case SubagentSpawned spawned:
                Spawn(spawned, session, context, tables);
                break;
            case SubagentRunning running:
                Run(running, session, context, tables);
                break;
            case SubagentCheckpointed checkpointed:
                Checkpoint(checkpointed, session, context, tables);
                break;
            case SubagentCompleted completed:
                End(completed.SubagentId, SubagentState.Completed, completed.Summary, completed.ResultArtifact, session, context, tables);
                break;
            case SubagentFailed failed:
                End(failed.SubagentId, SubagentState.Failed, failed.Reason, null, session, context, tables);
                break;
            case SubagentCancelled cancelled:
                End(cancelled.SubagentId, SubagentState.Cancelled, null, null, session, context, tables);
                break;
            case SubagentSuspended suspended:
                Suspend(suspended, session, context, tables);
                break;
        }
    }

    /// <summary>The id of the child of <paramref name="operation"/>: <c>sub_</c> and the first 32 hex digits of SHA-256 of the operation's id.</summary>
    public static SubagentId IdOf(OperationId operation)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(TypedId.Format(operation)));
        return SubagentId.FromValue(UInt128.Parse(Convert.ToHexStringLower(hash)[..32], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// A child session's <c>session.created</c>: it names its parent and its subagent, which was spawned on the
    /// parent's stream for exactly this session, and it works in its parent's workspace.
    /// </summary>
    public static void OnChildCreated(SessionCreated created, SessionId id, JournalTables tables)
    {
        if (created.ParentSessionId is null != created.SubagentId is null)
        {
            throw Reject.InvalidPayload("A child session names both its parent and its subagent, or neither.");
        }

        if (created.SubagentId is not { } subagentId)
        {
            return;
        }

        SubagentRow? child = tables.Subagents.Find(subagentId);
        SessionRow? parent = tables.Sessions.Find(created.ParentSessionId!.Value);
        if (child is not { State: SubagentState.Spawned } || child.ParentSessionId != created.ParentSessionId || child.ChildSessionId != id
            || parent is not { State: SessionState.Active } || parent.WorkspaceId != created.WorkspaceId || created.Mode is not null)
        {
            throw Reject.Precondition($"Session {id} is created only as the spawned child {subagentId} of an active parent, in its workspace, with its mode.");
        }
    }

    private static void Spawn(SubagentSpawned spawned, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "A child cannot be spawned while");
        if (session.ParentSessionId is not null)
        {
            throw Reject.Precondition($"Session {session.SessionId} is a child; a child spawns no child.");
        }

        if (tables.Subagents.Find(spawned.SubagentId) is not null)
        {
            throw Reject.AlreadyExists($"Subagent {spawned.SubagentId}");
        }

        // Each limit is optional (row D-P8-124): a turn limit is 1 to 25 or none, a time or token limit at least 1, none at the type's largest value.
        SubagentLimits limits = spawned.Limits;
        if (spawned.SubagentId != IdOf(spawned.OperationId) || spawned.Profile == SubagentProfile.None
            || (limits.LimitsTurns && limits.Turns is < 1 or > MaxTurns) || limits.WallClockMs < 1 || limits.Tokens < 1)
        {
            throw Reject.InvalidPayload($"A child is named after its operation, has a profile, and limits of 1 to {MaxTurns} turns or none, and a time and tokens of at least 1 or none.");
        }

        // An implement child alone claims paths; a role is one of the three, and only a builder or a checker names its item.
        if (spawned.Claims is { } claims && (spawned.Profile != SubagentProfile.Implement || claims.Count is 0 or > MaxClaims || claims.Any(static claim => claim.Length is 0 or > MaxClaimLength)))
        {
            throw Reject.InvalidPayload($"Only an implement child claims paths: 1 to {MaxClaims} of them, each 1 to {MaxClaimLength} characters.");
        }

        if ((spawned.Role is { } role && !SubagentRoles.All.Contains(role, StringComparer.Ordinal))
            || (spawned.Item is { } item && (item is < 1 or > MaxItem || spawned.Role is not (SubagentRoles.Build or SubagentRoles.Verify))))
        {
            throw Reject.InvalidPayload($"A child's role is {string.Join(", ", SubagentRoles.All)}; a builder or a checker names its item, 1 to {MaxItem}.");
        }

        // A reviewer is spawned by the check that asked for the review, an explore child read-only like any (2026-12-10); every other
        // child by a task.
        OperationRow operation = OperationRules.Load(spawned.OperationId, session, tables);
        bool review = string.Equals(spawned.Role, SubagentRoles.Review, StringComparison.Ordinal);
        string spawner = review ? CheckTool : TaskTool;
        if (!string.Equals(operation.Kind, spawner, StringComparison.Ordinal) || operation.State != OperationState.Started
            || (review && (spawned.Profile != SubagentProfile.Explore || spawned.Item is not null)))
        {
            throw Reject.Precondition($"A child is spawned by a started task operation, a reviewer read-only by a started check operation; {operation.OperationId} is a {operation.Kind} operation, {operation.State}.");
        }

        // A child's session is a new one: neither the parent nor any session that exists.
        if (tables.Sessions.Find(spawned.ChildSessionId) is not null)
        {
            throw Reject.AlreadyExists($"Session {spawned.ChildSessionId}");
        }

        if (tables.Subagents.CountRunning(session.SessionId) >= MaxRunning)
        {
            throw new JournalException(ErrorCodes.ProjectionCapacity, $"Session {session.SessionId} runs {MaxRunning} children already.");
        }

        tables.Subagents.Write(new SubagentRow(
            spawned.SubagentId, session.SessionId, operation.OperationId, spawned.ChildSessionId, spawned.Profile, SubagentState.Spawned,
            Run: 0, Turns: 0, limits, ResultArtifactId: null, Summary: null, context.Epoch, context.Seq, context.Seq));
    }

    private static void Run(SubagentRunning running, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "A child cannot run while");
        SubagentRow child = Load(running.SubagentId, session, tables);
        int expected = child.State switch
        {
            SubagentState.Spawned => 1,
            SubagentState.Checkpointed => child.Run,
            SubagentState.Suspended => child.Run + 1,
            _ => throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: subagent {child.SubagentId} is {child.State}; it cannot run."),
        };
        if (running.Run != expected)
        {
            throw Reject.Precondition($"Subagent {child.SubagentId} is {child.State}; it runs as run {expected}, not {running.Run}.");
        }

        if (tables.Sessions.Find(child.ChildSessionId) is not { State: not SessionState.Closed })
        {
            throw Reject.Precondition($"The session {child.ChildSessionId} of subagent {child.SubagentId} is not created, or is closed.");
        }

        tables.Subagents.Write(child with { State = SubagentState.Running, Run = running.Run, EpochLastActive = context.Epoch, LastSeq = context.Seq });
    }

    private static void Checkpoint(SubagentCheckpointed checkpointed, SessionRow session, in EventContext context, JournalTables tables)
    {
        SubagentRow child = Load(checkpointed.SubagentId, session, tables);
        if (child.State != SubagentState.Running)
        {
            throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: subagent {child.SubagentId} is {child.State}; only a running child checkpoints.");
        }

        if (checkpointed.Turn < Math.Max(1, child.Turns) || checkpointed.Turn > child.Limits.Turns
            || checkpointed.Summary.Length is 0 or > MaxSummary || checkpointed.EvidenceRefs.Count > MaxReferences)
        {
            throw Reject.InvalidPayload($"A checkpoint names a turn within the child's turn limit, if it has one, no earlier than its last, a summary of 1 to {MaxSummary} and at most {MaxReferences} references.");
        }

        SessionRow childSession = tables.Sessions.Find(child.ChildSessionId) ?? throw Reject.NotFound($"Session {child.ChildSessionId}");
        foreach (string reference in checkpointed.EvidenceRefs)
        {
            References.Require(reference, childSession, tables);
        }

        tables.Subagents.AddCheckpoint(new SubagentCheckpointRow(
            child.SubagentId, tables.Subagents.CountCheckpoints(child.SubagentId) + 1, child.Run, checkpointed.Turn, checkpointed.Summary,
            References.Canonical(checkpointed.EvidenceRefs), context.Seq));
        tables.Subagents.Write(child with { State = SubagentState.Checkpointed, Turns = checkpointed.Turn, LastSeq = context.Seq });
    }

    private static void End(SubagentId id, SubagentState to, string? text, ArtifactId? result, SessionRow session, in EventContext context, JournalTables tables)
    {
        SubagentRow child = Load(id, session, tables);
        bool from = to == SubagentState.Completed
            ? child.State is SubagentState.Running or SubagentState.Checkpointed
            : child.State is SubagentState.Spawned or SubagentState.Running or SubagentState.Checkpointed or SubagentState.Suspended;
        if (!from)
        {
            throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: subagent {child.SubagentId} is {child.State}; it cannot become {to}.");
        }

        if (text is { Length: 0 or > MaxSummary })
        {
            throw Reject.InvalidPayload($"A child's summary or reason is 1 to {MaxSummary} UTF-16 units.");
        }

        if (result is { } artifact && tables.Artifacts.Find(artifact)?.SessionId != child.ChildSessionId)
        {
            throw Reject.NotFound($"Artifact {artifact} of session {child.ChildSessionId}");
        }

        tables.Subagents.Write(child with { State = to, ResultArtifactId = result, Summary = text, LastSeq = context.Seq });
    }

    private static void Suspend(SubagentSuspended suspended, SessionRow session, in EventContext context, JournalTables tables)
    {
        SubagentRow child = Load(suspended.SubagentId, session, tables);
        if (child.State is not (SubagentState.Running or SubagentState.Checkpointed) || child.EpochLastActive >= context.Epoch)
        {
            throw new JournalException(ErrorCodes.IllegalTransition, $"Illegal transition: only a child running in an earlier epoch is suspended; subagent {child.SubagentId} is {child.State}.");
        }

        tables.Subagents.Write(child with { State = SubagentState.Suspended, LastSeq = context.Seq });
    }

    /// <summary>The child, which must be one of this parent.</summary>
    private static SubagentRow Load(SubagentId id, SessionRow session, JournalTables tables) =>
        tables.Subagents.Find(id) is { } child && child.ParentSessionId == session.SessionId
            ? child
            : throw Reject.NotFound($"Subagent {id} of session {session.SessionId}");
}
