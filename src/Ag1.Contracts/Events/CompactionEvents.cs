using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

// Journal schema 6 (design spec P4.4 contracts 12, 13 and 18; plan revision 35, design notes D7,
// D12 and D13): summarising compaction, the repetition guard, and the outcome of an undo.

/// <summary>
/// <c>compaction.reserved</c>: a summarising compaction begins; the session admits no new turn until it is
/// activated or abandoned.
/// </summary>
/// <param name="CompactionId">The compaction.</param>
/// <param name="StreamVersion">The session stream's version, which the activation's batch must expect.</param>
/// <param name="PolicyRevision">The policy revision captured.</param>
/// <param name="ProfileId">The model profile captured.</param>
/// <param name="PromptDigest">The digest of the system prompt captured.</param>
public sealed record CompactionReserved(CompactionId CompactionId, long StreamVersion, PolicyRevision PolicyRevision, string ProfileId, Sha256Digest PromptDigest) : EventPayload;

/// <summary><c>compaction.activated</c>: the summary stands in for the messages before the cut.</summary>
/// <param name="CompactionId">The compaction.</param>
/// <param name="SummaryRef">The artifact that holds the summary.</param>
/// <param name="CutSeq">The last message the summary covers.</param>
/// <param name="KeptFromSeq">The first message kept verbatim.</param>
/// <param name="PinnedSeq">
/// The user's message of the turn the compaction ran in, when the cut is after it: it is not summarised but stands verbatim, right after
/// the summary marker (audit 2026-12-02, V7). Absent in an activation of an earlier build, which summarised it with the rest.
/// </param>
/// <param name="TrajectoryRef">
/// The archive of what the summary stands for, every message and marker up to the cut as it was last sent (audit 2026-12-02, X4), which the
/// summary marker names. Absent in an activation of an earlier build, which named none.
/// </param>
public sealed record CompactionActivated(CompactionId CompactionId, ArtifactId SummaryRef, long CutSeq, long KeptFromSeq, long? PinnedSeq = null, ArtifactId? TrajectoryRef = null) : EventPayload;

/// <summary><c>compaction.abandoned</c>: the compaction ends without changing the context.</summary>
/// <param name="CompactionId">The compaction.</param>
/// <param name="Reason">Why, in words.</param>
public sealed record CompactionAbandoned(CompactionId CompactionId, string Reason) : EventPayload;

/// <summary><c>guard.observed</c>: the repetition guard saw a call and its result.</summary>
/// <param name="Tool">The tool.</param>
/// <param name="ArgsDigest">The digest of its arguments.</param>
/// <param name="ResultDigest">The digest of its result.</param>
/// <param name="TargetRevision">The revision of the file it targets, when it targets one.</param>
public sealed record GuardObserved(string Tool, Sha256Digest ArgsDigest, Sha256Digest ResultDigest, Sha256Digest? TargetRevision = null) : EventPayload
{
    /// <summary>A failed test run grouped by selection and process status, in addition to its exact shell observation.</summary>
    public const string TestFailure = "shell.test.failure";

    /// <summary>Slow tests may take longer than the general two-minute guard window.</summary>
    public static TimeSpan WindowFor(string tool, TimeSpan ordinary) =>
        string.Equals(tool, TestFailure, StringComparison.Ordinal) ? TimeSpan.FromMinutes(30) : ordinary;
}

/// <summary><c>guard.blocked</c>: the guard refused a call it had seen twice with the same result.</summary>
/// <param name="Tool">The tool.</param>
/// <param name="ArgsDigest">The digest of its arguments.</param>
/// <param name="TargetRevision">The revision of the file it targets, when it targets one.</param>
public sealed record GuardBlocked(string Tool, Sha256Digest ArgsDigest, Sha256Digest? TargetRevision = null) : EventPayload;

/// <summary><c>guard.cleared</c>: a successful mutation of a target clears what the guard saw of it.</summary>
/// <param name="TargetRevision">The revision of the file before the mutation.</param>
public sealed record GuardCleared(Sha256Digest TargetRevision) : EventPayload;

/// <summary><c>undo.completed</c>: the before-image of a write or edit was restored.</summary>
/// <param name="OperationId">The operation undone.</param>
/// <param name="BeforeDigest">The digest of the file restored.</param>
/// <param name="AfterDigest">The digest the file had, which was the operation's after-digest.</param>
public sealed record UndoCompleted(OperationId OperationId, Sha256Digest BeforeDigest, Sha256Digest AfterDigest) : EventPayload;

/// <summary><c>undo.not_applied</c>: the undo was refused, and nothing was written.</summary>
/// <param name="OperationId">The operation.</param>
/// <param name="Reason">Why, as a stable error code or in words.</param>
public sealed record UndoNotApplied(OperationId OperationId, string Reason) : EventPayload;
