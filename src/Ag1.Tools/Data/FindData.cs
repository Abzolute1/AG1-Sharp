namespace Ag1.Tools.Data;

/// <summary>What <c>find</c> found: paths relative to the workspace root. <c>Coverage</c>, when present, says what the walk left out.</summary>
/// <param name="Paths">The paths found.</param>
/// <param name="Truncated">Whether the search stopped at its limit or its result budget.</param>
/// <param name="Coverage">What the walk left out; null when it left out nothing.</param>
public sealed record FindData(IReadOnlyList<string> Paths, bool Truncated, SearchCoverage? Coverage = null);
