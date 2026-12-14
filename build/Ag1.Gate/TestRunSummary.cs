namespace Ag1.Gate;

/// <summary>The counters of one test project's run, read from its TRX report.</summary>
/// <param name="Project">The test project name.</param>
/// <param name="Total">Tests discovered.</param>
/// <param name="Passed">Tests that passed.</param>
/// <param name="Failed">Tests that failed.</param>
/// <param name="Skipped">Tests that did not run.</param>
internal sealed record TestRunSummary(string Project, int Total, int Passed, int Failed, int Skipped);
