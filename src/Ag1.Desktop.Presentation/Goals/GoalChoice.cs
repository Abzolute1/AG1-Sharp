using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Goals;

/// <summary>
/// What a goal started from the composer carries beyond its objective, as the owner last chose it for a folder (row D-P8-87): its
/// acceptance criteria, one per line, and its budget, a preset or the owner's own numbers.
/// </summary>
/// <param name="Criteria">The criteria as typed, one per line; empty for none.</param>
/// <param name="Preset">The preset's key, or <see cref="GoalPreset.CustomKey"/>.</param>
/// <param name="Custom">The owner's own numbers, kept while another preset is chosen; a member that is absent has no limit.</param>
public sealed record GoalChoice(string Criteria, string Preset, GoalBudgetBody Custom)
{
    /// <summary>No criteria, the Standard budget.</summary>
    public static GoalChoice Default { get; } = new(string.Empty, GoalPreset.Standard.Key, GoalPreset.Defaults);

    /// <summary>
    /// Whether nothing was ever chosen for the folder (row D-P8-115): the goal then sends no budgets and the Host applies its rule for the
    /// session's model, which <see cref="DefaultFor"/> shows. Not kept in the file.
    /// </summary>
    public bool IsDefault { get; init; }

    /// <summary>The choice of a folder never chosen for: the preset the Host's rule gives the model, Standard when priced and Overnight otherwise.</summary>
    public static GoalChoice DefaultFor(bool priced) => Default with { Preset = GoalPreset.DefaultFor(priced).Key, IsDefault = true };

    /// <summary>Whether the owner's own numbers are chosen.</summary>
    public bool IsCustom => string.Equals(Preset, GoalPreset.CustomKey, StringComparison.Ordinal);

    /// <summary>The budgets the goal starts with; null for a folder never chosen for, whose budgets the Host's rule gives.</summary>
    public GoalBudgetBody? Budgets => IsDefault ? null : IsCustom ? Custom : GoalPreset.Of(Preset).Budgets;

    /// <summary>The criteria, one per non-empty line, trimmed; at most 20, as the Host takes them.</summary>
    public IReadOnlyList<string> CriteriaList => [.. Criteria.Split('\n').Select(static line => line.Trim()).Where(static line => line.Length > 0).Take(MaxCriteria)];

    /// <summary>The most criteria a goal takes (<c>GoalSpec.MaxCriteria</c>).</summary>
    public const int MaxCriteria = 20;

    /// <summary>The budget's name as the menu says it: <c>Standard budget</c>, <c>No limit</c>, <c>Custom budget</c>.</summary>
    public string BudgetName => IsCustom ? "Custom budget" : string.Equals(Preset, GoalPreset.NoLimit.Key, StringComparison.Ordinal) ? GoalPreset.NoLimit.Label : GoalPreset.Of(Preset).Label + " budget";

    /// <summary>What the Goal row of the menu says under its name: the budget's name, and how many criteria there are.</summary>
    public string Summary
    {
        get
        {
            int count = CriteriaList.Count;
            return count switch
            {
                0 => BudgetName,
                1 => BudgetName + " · 1 criterion",
                _ => BudgetName + " · " + count.ToString(System.Globalization.CultureInfo.CurrentCulture) + " criteria",
            };
        }
    }

    /// <summary>
    /// Why the choice cannot start a goal, in one sentence; null when it can: too many criteria, or a number that makes no sense. A
    /// criterion has no length of its own (row D-P8-119): only the Host knows what one goal holds, and it says so.
    /// </summary>
    public string? Problem
    {
        get
        {
            string[] lines = [.. Criteria.Split('\n').Select(static line => line.Trim()).Where(static line => line.Length > 0)];
            if (lines.Length > MaxCriteria)
            {
                return $"A goal takes at most {MaxCriteria} criteria; remove {lines.Length - MaxCriteria}.";
            }

            return IsCustom ? GoalNumbers.Problem(Custom) : null;
        }
    }
}
