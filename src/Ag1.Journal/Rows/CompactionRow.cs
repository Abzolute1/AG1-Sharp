using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>compactions</c> projection: one summarising compaction of a session (P4.4 contract 13, schema 6).</summary>
/// <param name="CompactionId">The compaction.</param>
/// <param name="SessionId">The session.</param>
/// <param name="State">Where it stands.</param>
/// <param name="StreamVersion">The stream version it captured: the version of its own reservation event.</param>
/// <param name="PolicyRevision">The session's policy revision it captured.</param>
/// <param name="ProfileId">The model profile it captured.</param>
/// <param name="PromptDigest">The system prompt digest it captured.</param>
/// <param name="SummaryRef">The summary artifact, once activated.</param>
/// <param name="CutSeq">The last message it covers, once activated.</param>
/// <param name="KeptFromSeq">The first message kept verbatim, once activated.</param>
/// <param name="Reason">Why it was abandoned.</param>
/// <param name="ReservedSeq">The sequence number of its reservation.</param>
/// <param name="ClosedSeq">The sequence number of its activation or abandonment.</param>
public sealed record CompactionRow(
    CompactionId CompactionId,
    SessionId SessionId,
    CompactionState State,
    long StreamVersion,
    PolicyRevision PolicyRevision,
    string ProfileId,
    Sha256Digest PromptDigest,
    ArtifactId? SummaryRef,
    long? CutSeq,
    long? KeptFromSeq,
    string? Reason,
    Seq ReservedSeq,
    Seq? ClosedSeq);
