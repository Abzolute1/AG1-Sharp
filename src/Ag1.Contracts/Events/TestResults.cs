namespace Ag1.Contracts.Events;

/// <summary>
/// The certified results of a failed test run (design spec AC-4.13; plan revision 60,
/// design notes B2): the runner's own counts of the tests it ran and skipped, and every test
/// that did not pass, each named once in ordinal order. A receipt carries them only when its output proved them.
/// </summary>
/// <param name="Total">The runner's count of tests.</param>
/// <param name="Skipped">Its count of skipped tests.</param>
/// <param name="FailedTests">The tests that failed, sorted by ordinal, each once; as many as the runner counted failed.</param>
public sealed record TestResults(int Total, int Skipped, IReadOnlyList<string> FailedTests)
{
    /// <summary>The most failing tests one receipt names (B2).</summary>
    public const int MaxFailedTests = 256;

    /// <summary>The longest test name, in UTF-16 units (B2).</summary>
    public const int MaxNameLength = 512;

    /// <summary>
    /// Whether a run with these results is subtracted by <paramref name="baseline"/> (B4): the same total and skipped count,
    /// and no test failing that did not fail at baseline. With the counts equal, every test the baseline ran ran again, and
    /// every one that did not fail at baseline passed or was skipped as it was.
    /// </summary>
    public bool IsSubtractedBy(TestResults baseline) =>
        Total == baseline.Total
        && Skipped == baseline.Skipped
        && FailedTests.All(test => baseline.FailedTests.Contains(test, StringComparer.Ordinal));

    /// <summary>Whether these results are well formed (B2): counts that fit, and 1 to 256 names in ordinal order, each once and 1 to 512 units.</summary>
    public bool IsWellFormed() =>
        FailedTests.Count is >= 1 and <= MaxFailedTests
        && Skipped >= 0
        && Total >= FailedTests.Count + Skipped
        && FailedTests.All(static test => test.Length is >= 1 and <= MaxNameLength)
        && FailedTests.Zip(FailedTests.Skip(1)).All(static pair => string.CompareOrdinal(pair.First, pair.Second) < 0);

    /// <summary>Value equality, the failing tests one by one.</summary>
    public bool Equals(TestResults? other) =>
        other is not null && Total == other.Total && Skipped == other.Skipped && Same.Items(FailedTests, other.FailedTests);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Total, Skipped, FailedTests.Count);
}
