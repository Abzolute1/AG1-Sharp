namespace Ag1.LiveSmoke;

/// <summary>One line of a run's <c>transcript.jsonl</c>: the run's settings first, then each request as it closes, each scenario as it ends, and the totals last.</summary>
/// <param name="Kind"><c>run</c>, <c>request</c>, <c>scenario</c> or <c>totals</c>.</param>
/// <param name="Run">The settings, on the <c>run</c> line.</param>
/// <param name="Request">The request, on a <c>request</c> line.</param>
/// <param name="Scenario">The scenario, on a <c>scenario</c> line.</param>
/// <param name="Totals">The totals, on the <c>totals</c> line.</param>
internal sealed record TranscriptLine(string Kind, RunFacts? Run = null, Exchange? Request = null, ScenarioResult? Scenario = null, RunTotals? Totals = null);
