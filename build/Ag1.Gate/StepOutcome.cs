namespace Ag1.Gate;

/// <summary>A finished step as it appears in the gate report.</summary>
/// <param name="Id">The step id.</param>
/// <param name="Title">The step name.</param>
/// <param name="Passed">The verdict.</param>
/// <param name="Duration">How long the step took.</param>
/// <param name="Detail">The evidence.</param>
/// <param name="Commands">The child processes the step ran.</param>
internal sealed record StepOutcome(
    string Id,
    string Title,
    bool Passed,
    TimeSpan Duration,
    string Detail,
    IReadOnlyList<CommandResult> Commands);
