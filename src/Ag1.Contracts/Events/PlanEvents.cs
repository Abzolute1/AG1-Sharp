using Ag1.Domain.Ids;

namespace Ag1.Contracts.Events;

// Journal schema 16 (2026-12-10, plan-first slices 2 to 6): a goal's plan is drafted in the journal while the model reads, carried
// into the work once accepted, revised with a reason, and each step's check is recorded with what its products were when it ran.

/// <summary>A file a goal names as its specification, as it was when the goal started.</summary>
/// <param name="Path">The file, relative to the workspace root.</param>
/// <param name="Sha256">The digest of the whole file, as 64 lowercase hex digits.</param>
/// <param name="Lines">How many lines it has.</param>
public sealed record GoalSpecFile(string Path, string Sha256, int Lines);

/// <summary>
/// <c>plan.drafted</c>: the draft of a goal's plan changed while the goal is planned; the latest is the one a submission puts to the
/// owner. The whole draft is in the event, so that the harness shows it at every request without reading a blob.
/// </summary>
/// <param name="GoalId">The goal.</param>
/// <param name="Plan">The whole draft as canonical JSON, at most 256 KiB.</param>
public sealed record PlanDrafted(GoalId GoalId, string Plan) : EventPayload;

/// <summary>
/// <c>plan.revised</c>: the model changed the accepted plan while the goal works on it, with why. The owner sees it in the record; it
/// asks nobody.
/// </summary>
/// <param name="GoalId">The goal.</param>
/// <param name="PlanId">The accepted plan.</param>
/// <param name="Version">The plan's new version: 2 for the first revision, one more for each after.</param>
/// <param name="Plan">The whole revised plan as canonical JSON, at most 256 KiB.</param>
/// <param name="Reason">Why, in the model's words.</param>
public sealed record PlanRevised(GoalId GoalId, PlanId PlanId, int Version, string Plan, string Reason) : EventPayload;

/// <summary>A product of a plan's step as a check found it.</summary>
/// <param name="Path">The file.</param>
/// <param name="Sha256">Its digest as 64 lowercase hex digits; null when the file did not exist.</param>
public sealed record StepProduct(string Path, string? Sha256 = null);

/// <summary>
/// <c>plan.step_checked</c>: a shell command that is a step's check ran in the goal, and how its products were right after. A step is
/// done only while its products are as a passing run found them.
/// </summary>
/// <param name="GoalId">The goal.</param>
/// <param name="PlanId">The accepted plan.</param>
/// <param name="Step">The step's id.</param>
/// <param name="OperationId">The shell operation that ran the check.</param>
/// <param name="Passed">Whether it exited 0 and its output held what the step expects.</param>
/// <param name="Products">Each of the step's products, with its digest after the run.</param>
public sealed record PlanStepChecked(GoalId GoalId, PlanId PlanId, string Step, OperationId OperationId, bool Passed, IReadOnlyList<StepProduct> Products) : EventPayload
{
    /// <summary>Value equality, including the products one by one.</summary>
    public bool Equals(PlanStepChecked? other) =>
        other is not null && GoalId == other.GoalId && PlanId == other.PlanId && string.Equals(Step, other.Step, StringComparison.Ordinal)
        && OperationId == other.OperationId && Passed == other.Passed && Same.Items(Products, other.Products);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(GoalId, PlanId, Step, OperationId, Passed, Products.Count);
}
