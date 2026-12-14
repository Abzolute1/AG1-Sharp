using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>plans</c> projection: one plan submitted for a goal, and the user's answer (P4.4 contract 16).</summary>
/// <param name="PlanId">The plan.</param>
/// <param name="GoalId">The goal.</param>
/// <param name="OperationId">The <c>submit_plan</c> operation, whose approval is the answer.</param>
/// <param name="PlanDigest">The digest of the canonical plan, which is the blob stored under it.</param>
/// <param name="State">Submitted, accepted or rejected.</param>
/// <param name="Reason">What the user said when rejecting it.</param>
/// <param name="SubmittedSeq">The sequence number of its <c>goal.plan_submitted</c>.</param>
/// <param name="DecidedSeq">The sequence number of its <c>plan.accepted</c> or <c>plan.rejected</c>.</param>
public sealed record PlanRow(PlanId PlanId, GoalId GoalId, OperationId OperationId, Sha256Digest PlanDigest, PlanState State, string? Reason, Seq SubmittedSeq, Seq? DecidedSeq);
