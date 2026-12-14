namespace Ag1.Contracts.Events;

/// <summary>
/// The goal a harness offer to plan first waits on (2026-12-11), recorded with its <c>offer.made</c> so that the owner's answer starts it
/// after a restart of the Host exactly as before: everything the owner's start gave, with the budgets as they were then resolved. Its mode
/// is the answer's, so it is not kept; a goal offered plan first was never plan first, nor accepted by rule.
/// </summary>
/// <param name="Objective">The objective.</param>
/// <param name="Criteria">The acceptance criteria.</param>
/// <param name="AllowTestChanges">Whether the goal may change what its verifiers' protected globs match.</param>
/// <param name="Budgets">The budgets the start resolved.</param>
/// <param name="Requirements">The non-negotiable requirements; absent when there are none.</param>
/// <param name="Rigorous">True for a rigorous goal; absent otherwise.</param>
/// <param name="Specs">The specification files; absent when there are none.</param>
public sealed record OfferedGoal(
    string Objective,
    IReadOnlyList<string> Criteria,
    bool AllowTestChanges,
    GoalBudgets Budgets,
    IReadOnlyList<GoalRequirement>? Requirements = null,
    bool? Rigorous = null,
    IReadOnlyList<string>? Specs = null)
{
    /// <summary>Value equality, the lists one by one.</summary>
    public bool Equals(OfferedGoal? other) =>
        other is not null
        && string.Equals(Objective, other.Objective, StringComparison.Ordinal)
        && Same.Items(Criteria, other.Criteria)
        && AllowTestChanges == other.AllowTestChanges
        && Budgets == other.Budgets
        && (Requirements ?? []).SequenceEqual(other.Requirements ?? [])
        && Rigorous == other.Rigorous
        && Same.Items(Specs ?? [], other.Specs ?? []);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Objective, Criteria.Count, Budgets);
}
