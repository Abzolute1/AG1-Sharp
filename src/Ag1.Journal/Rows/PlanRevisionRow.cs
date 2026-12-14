using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>plan_revisions</c> projection (schema 16): one version of an accepted plan after its first.</summary>
/// <param name="PlanId">The plan.</param>
/// <param name="Version">The version, 2 or more.</param>
/// <param name="PlanDigest">The digest of the revised plan, the blob stored under it.</param>
/// <param name="Reason">Why it was revised.</param>
/// <param name="RevisedSeq">The sequence number of its <c>plan.revised</c>.</param>
public sealed record PlanRevisionRow(PlanId PlanId, int Version, Sha256Digest PlanDigest, string Reason, Seq RevisedSeq);
