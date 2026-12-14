namespace Ag1.Desktop.Presentation.Goals;

/// <summary>One check pinned at a goal's start in the tracker (row D-P8-87): its name, its latest result in words, and when it ran.</summary>
/// <param name="Name">The verifier, as the folder names it, for example <c>dotnet-test</c>.</param>
/// <param name="Result">Its latest result in words: <c>Passed</c>, <c>Failed, out of date</c>, <c>Not run yet</c>.</param>
/// <param name="When">When it last ran, as a time of day or a date; empty when it never ran.</param>
/// <param name="Passed">Whether its latest result passed and still stands for the files.</param>
public sealed record GoalCheck(string Name, string Result, string When, bool Passed)
{
    /// <summary>What the line shows at its end: the result, and when.</summary>
    public string Trail => When.Length == 0 ? Result : Result + " · " + When;

    /// <summary>Its automation id.</summary>
    public string AutomationId => "details.goal.check." + Name;

    /// <summary>What a screen reader says.</summary>
    public string AccessibleName => Name + ": " + Trail;
}
