namespace Ag1.Gate.Steps;

/// <summary>
/// One id of the exam: the tests that meet it, or the gap that keeps it from passing. Evidence whose project is
/// <see cref="GateStep"/> names a step of the same gate run, which must have passed (plan revision 130, H9).
/// </summary>
internal sealed record ExamItem(string Id, string Section, string Scenario, IReadOnlyList<(string Project, string Class)> Evidence, string? Gap)
{
    /// <summary>The project of evidence that is a gate step's outcome, by its id.</summary>
    public const string GateStep = "gate";
}
