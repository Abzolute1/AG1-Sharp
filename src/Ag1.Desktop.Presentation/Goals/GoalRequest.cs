using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Goals;

/// <summary>A message the composer sends as a goal that works at once (row D-P8-87): its criteria and its budgets; the message is its objective.</summary>
/// <param name="Criteria">Its acceptance criteria, none or more.</param>
/// <param name="Budgets">Its budgets; null for the Host's rule for the session's model (row D-P8-115), a member left out for no limit.</param>
public sealed record GoalRequest(IReadOnlyList<string> Criteria, GoalBudgetBody? Budgets)
{
    /// <summary>The <c>goal.start</c> of <paramref name="objective"/> in <paramref name="session"/>, direct.</summary>
    public GoalStartBody Body(Ag1.Domain.Ids.SessionId session, string objective) =>
        new(session, objective, Criteria.Count == 0 ? null : Criteria, GoalModes.Direct, Budgets: Budgets);
}
