using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>leases</c> projection (design spec P4.4 contract 6, schema 6).</summary>
/// <param name="SessionId">The session whose context the artifact is pinned in.</param>
/// <param name="ArtifactId">The artifact.</param>
/// <param name="Minutes">For how long it was last granted.</param>
/// <param name="Active">Whether the lease is in force.</param>
/// <param name="Ended">Why it ended, once it did.</param>
/// <param name="ReleasedBy">The receipt that released it, for a lease a receipt released.</param>
/// <param name="GrantedSeq">The sequence number of its last <c>lease.granted</c>.</param>
/// <param name="ExpiresUtc">When it expires, from the stamped time of that grant.</param>
/// <param name="ClosedSeq">The sequence number of the event that ended it.</param>
public sealed record LeaseRow(
    SessionId SessionId,
    ArtifactId ArtifactId,
    int Minutes,
    bool Active,
    LeaseRelease? Ended,
    VerificationId? ReleasedBy,
    Seq GrantedSeq,
    DateTimeOffset ExpiresUtc,
    Seq? ClosedSeq);
