using System.Globalization;

namespace Ag1.Desktop.Presentation.Goals;

/// <summary>
/// One of a goal's budgets in the tracker (row D-P8-87): its name, what is spent of what it allows, and a thin bar's fill; a budget
/// without a limit shows what is spent as a plain figure, with no bar (row D-P8-115).
/// </summary>
/// <param name="Name">The budget's name: <c>Time</c>, <c>Requests</c>, <c>Tool calls</c> or <c>Tokens</c>.</param>
/// <param name="Figure">What is spent of what it allows, <c>1 h 12 min of 16 h</c>, <c>41 of 3,000</c>; without a limit what is spent, <c>52 min</c>, <c>1.2M tokens</c>.</param>
/// <param name="Fill">How much is spent, from 0 to 1; 0 without a limit.</param>
/// <param name="Key">Its key in its automation id: <c>time</c>, <c>requests</c>, <c>tools</c> or <c>tokens</c>.</param>
/// <param name="Limited">Whether the budget has a limit, so that its bar shows.</param>
public sealed record GoalMeter(string Name, string Figure, double Fill, string Key, bool Limited = true)
{
    /// <summary>Its automation id.</summary>
    public string AutomationId => "details.goal.budget." + Key;

    /// <summary>What a screen reader says: the name, the figure and the share spent, or that it has no limit.</summary>
    public string AccessibleName => Limited
        ? string.Create(CultureInfo.CurrentCulture, $"{Name}: {Figure}, {Math.Round(Fill * 100)} percent used")
        : Name + ": " + Figure + " so far, no limit";
}
