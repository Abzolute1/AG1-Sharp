namespace Ag1.Kernel.Goals;

/// <summary>A decision several steps of a plan rely on: a data shape, a convention (2026-12-10).</summary>
/// <param name="Id">Its id, <c>D1</c> and so on.</param>
/// <param name="Text">The decision, in one line.</param>
internal sealed record PlanDecision(string Id, string Text);
