using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>guard_observations</c> projection: one call the repetition guard saw or blocked (P4.4 contract 12, schema 6).</summary>
/// <param name="SessionId">The session.</param>
/// <param name="ObservationSeq">The sequence number of its event.</param>
/// <param name="Tool">The tool.</param>
/// <param name="ArgsDigest">The digest of its arguments.</param>
/// <param name="TargetRevision">The revision of the file it targets, when it targets one.</param>
/// <param name="ResultDigest">The digest of its result, for a call that ran.</param>
/// <param name="ObservedUtc">The stamped time of its event.</param>
/// <param name="Blocked">Whether the guard blocked it.</param>
/// <param name="ClearedSeq">The sequence number of the <c>guard.cleared</c> that cleared it.</param>
public sealed record GuardObservationRow(
    SessionId SessionId,
    long ObservationSeq,
    string Tool,
    Sha256Digest ArgsDigest,
    Sha256Digest? TargetRevision,
    Sha256Digest? ResultDigest,
    DateTimeOffset ObservedUtc,
    bool Blocked,
    Seq? ClearedSeq);
