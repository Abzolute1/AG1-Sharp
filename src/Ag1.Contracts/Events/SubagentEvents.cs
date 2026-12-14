using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

// Journal schema 6 (design spec P4.4 contracts 14 and 15, §7.3.5 subagent; plan revision 35,
// design notes D8 and D12): a subagent's lifecycle on its parent's stream, and background jobs.

/// <summary>What a subagent may do.</summary>
public enum SubagentProfile
{
    /// <summary>Never a profile; the value of an unset field.</summary>
    None = 0,

    /// <summary>Read and run in T1.</summary>
    Explore,

    /// <summary>Change the workspace in T2, and run verifiers.</summary>
    Implement,
}

/// <summary>
/// The limits a subagent runs under. Each is optional (row D-P8-124, the owner's "do they have a magical cap as well not allowing them to
/// finish?" of 2026-12-05): a limit at its type's largest value, <see cref="NoLimit"/> or <see cref="NoLimitCount"/>, as for
/// <see cref="GoalBudgets"/>, is none. A child spawned since has a turn limit only when its parent gave one, and no time or token
/// limit; a journal from before holds 12 turns, 300,000 ms and 200,000 tokens, which still hold for that child.
/// </summary>
/// <param name="Turns">Turns, its model requests: 1 to 25, or <see cref="NoLimitCount"/>.</param>
/// <param name="WallClockMs">Wall-clock time of one run, in milliseconds, or <see cref="NoLimit"/>.</param>
/// <param name="Tokens">Model tokens, or <see cref="NoLimit"/>.</param>
public sealed record SubagentLimits(int Turns, long WallClockMs, long Tokens)
{
    /// <summary>The milliseconds or tokens of a limit that is none.</summary>
    public const long NoLimit = long.MaxValue;

    /// <summary>The turns of a limit that is none.</summary>
    public const int NoLimitCount = int.MaxValue;

    /// <summary>No limit at all, unless the parent gives <paramref name="turns"/>.</summary>
    public static SubagentLimits Of(int? turns) => new(turns ?? NoLimitCount, NoLimit, NoLimit);

    /// <summary>Whether the turns are limited.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LimitsTurns => Turns != NoLimitCount;

    /// <summary>Whether the time of one run is limited.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LimitsTime => WallClockMs != NoLimit;

    /// <summary>Whether the tokens are limited.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LimitsTokens => Tokens != NoLimit;
}

/// <summary><c>subagent.spawned</c>: the parent's <c>task</c> operation creates a child, which runs as a session of its own.</summary>
/// <param name="SubagentId">The child: <c>sub_</c> and the first 32 hex digits of SHA-256 of the operation id.</param>
/// <param name="OperationId">The parent's <c>task</c> operation.</param>
/// <param name="Profile">What the child may do.</param>
/// <param name="ChildSessionId">The child's own session.</param>
/// <param name="Limits">Its limits.</param>
/// <param name="Claims">
/// An implement child's claims (parallel subagents of 2026-12-03; an optional member of ADR-14): the workspace paths, files or
/// folders, it alone may write while it runs. Absent for an explore child, and for an implement child that claims the whole
/// workspace.
/// </param>
/// <param name="Role">
/// The child's part in an Ultra turn, one of <see cref="SubagentRoles"/> (an optional member of ADR-14); absent outside one.
/// </param>
/// <param name="Item">The work item of the Ultra turn's plan a builder or a checker works on, from 1; absent otherwise.</param>
public sealed record SubagentSpawned(SubagentId SubagentId, OperationId OperationId, SubagentProfile Profile, SessionId ChildSessionId, SubagentLimits Limits, IReadOnlyList<string>? Claims = null, string? Role = null, int? Item = null) : EventPayload
{
    /// <summary>Value equality, including the claims one by one.</summary>
    public bool Equals(SubagentSpawned? other) =>
        other is not null
        && SubagentId == other.SubagentId
        && OperationId == other.OperationId
        && Profile == other.Profile
        && ChildSessionId == other.ChildSessionId
        && Limits == other.Limits
        && (Claims is null ? other.Claims is null : other.Claims is not null && Same.Items(Claims, other.Claims))
        && string.Equals(Role, other.Role, StringComparison.Ordinal)
        && Item == other.Item;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(SubagentId, OperationId, Profile, ChildSessionId, Claims?.Count, Role, Item);
}

/// <summary>The parts a child plays in an Ultra turn (parallel subagents of 2026-12-03).</summary>
public static class SubagentRoles
{
    /// <summary>Reads the workspace to map the task, before the plan.</summary>
    public const string Scout = "scout";

    /// <summary>Builds one work item of the plan, within its claims.</summary>
    public const string Build = "build";

    /// <summary>Checks one finished work item against the plan and the tests, without having seen how it was built.</summary>
    public const string Verify = "verify";

    /// <summary>
    /// Reviews a goal's finished work against what the goal asked, in a context of its own, read-only, inside the goal's <c>check</c> of
    /// kind review (2026-12-10); not a part of an Ultra turn.
    /// </summary>
    public const string Review = "review";

    /// <summary>Every role.</summary>
    public static IReadOnlyList<string> All { get; } = [Scout, Build, Verify, Review];
}

/// <summary><c>subagent.running</c>: a run of the child begins; a resumed child begins a new run.</summary>
/// <param name="SubagentId">The child.</param>
/// <param name="Run">The run, counted from 1.</param>
public sealed record SubagentRunning(SubagentId SubagentId, int Run) : EventPayload;

/// <summary><c>subagent.checkpointed</c>: before every model request and after every tool result of the child.</summary>
/// <param name="SubagentId">The child.</param>
/// <param name="Turn">The child's turn.</param>
/// <param name="Summary">What it has found so far.</param>
/// <param name="EvidenceRefs">Its references, in the forms of contract 3.</param>
public sealed record SubagentCheckpointed(SubagentId SubagentId, int Turn, string Summary, IReadOnlyList<string> EvidenceRefs) : EventPayload
{
    /// <summary>Value equality, including the references one by one.</summary>
    public bool Equals(SubagentCheckpointed? other) =>
        other is not null
        && SubagentId == other.SubagentId
        && Turn == other.Turn
        && string.Equals(Summary, other.Summary, StringComparison.Ordinal)
        && Same.Items(EvidenceRefs, other.EvidenceRefs);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(SubagentId, Turn, EvidenceRefs.Count);
}

/// <summary><c>subagent.completed</c>: the child finished; its result is an artifact bound to the parent's operation.</summary>
/// <param name="SubagentId">The child.</param>
/// <param name="ResultArtifact">Its result.</param>
/// <param name="Summary">Its summary.</param>
public sealed record SubagentCompleted(SubagentId SubagentId, ArtifactId ResultArtifact, string Summary) : EventPayload;

/// <summary><c>subagent.failed</c>: the child ended without a result.</summary>
/// <param name="SubagentId">The child.</param>
/// <param name="Reason">Why, as a stable error code or in words.</param>
public sealed record SubagentFailed(SubagentId SubagentId, string Reason) : EventPayload;

/// <summary><c>subagent.cancelled</c>: the child was stopped.</summary>
/// <param name="SubagentId">The child.</param>
public sealed record SubagentCancelled(SubagentId SubagentId) : EventPayload;

/// <summary><c>subagent.suspended</c>: recovery found the child running in an earlier epoch.</summary>
/// <param name="SubagentId">The child.</param>
public sealed record SubagentSuspended(SubagentId SubagentId) : EventPayload;

/// <summary><c>job.intent</c>: a background job is about to start; committed before the launch.</summary>
/// <param name="JobId">The job.</param>
/// <param name="OperationId">The <c>job</c> operation that starts it.</param>
/// <param name="CommandDigest">The binding of the command that runs (plan revision 30).</param>
public sealed record JobIntent(JobId JobId, OperationId OperationId, Sha256Digest CommandDigest) : EventPayload;

/// <summary><c>job.running</c>: the job's process exists.</summary>
/// <param name="JobId">The job.</param>
/// <param name="Pid">Its process id.</param>
public sealed record JobRunning(JobId JobId, int Pid) : EventPayload;

/// <summary><c>job.exited</c>: the job ended; the last 64 KiB of its output is an artifact.</summary>
/// <param name="JobId">The job.</param>
/// <param name="ExitCode">Its exit code.</param>
/// <param name="OutputArtifact">The tail of its output.</param>
public sealed record JobExited(JobId JobId, int ExitCode, ArtifactId OutputArtifact) : EventPayload;

/// <summary><c>job.unknown</c>: recovery found the job of an earlier epoch; no process is adopted or signalled.</summary>
/// <param name="JobId">The job.</param>
public sealed record JobUnknown(JobId JobId) : EventPayload;
