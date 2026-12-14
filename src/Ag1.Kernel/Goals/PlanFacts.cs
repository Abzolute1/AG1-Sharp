namespace Ag1.Kernel.Goals;

/// <summary>What a plan is checked against (2026-12-10), gathered from the goal's journal and one contained digest run.</summary>
/// <param name="Specs">Each specification file of the goal, with what of it was read.</param>
/// <param name="Named">The files the goal's text names that do not exist: each must be produced by a step.</param>
/// <param name="Verifiers">The ids of the verifiers pinned for the goal.</param>
/// <param name="TodoRoom">How many more open items the to-do list holds.</param>
internal sealed record PlanFacts(IReadOnlyList<SpecReading> Specs, IReadOnlyList<string> Named, IReadOnlyList<string> Verifiers, int TodoRoom)
{
    /// <summary>The pinned verifiers that judge the whole goal once its steps are done, a rigorous goal's strength checks and review; no step names one.</summary>
    public IReadOnlyList<string> Whole { get; init; } = [];

    /// <summary>
    /// Those of <see cref="Named"/> the goal only runs, reads or opens (2026-12-11), such as a script a supervisor runs: a plan answers for
    /// one with a step that produces it or a decision that it is not this work's to make.
    /// </summary>
    public IReadOnlyList<string> UseOnly { get; init; } = [];
}
