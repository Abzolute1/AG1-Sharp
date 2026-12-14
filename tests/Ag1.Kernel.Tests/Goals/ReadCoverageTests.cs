using Ag1.Kernel.Goals;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>The line arithmetic of what a goal has read (2026-12-10).</summary>
public sealed class ReadCoverageTests
{
    [Fact]
    public void Overlapping_and_adjoining_ranges_merge_in_order()
    {
        IReadOnlyList<(int First, int Last)> merged = ReadCoverage.Merge([(401, 800), (1, 300), (301, 400), (900, 950), (940, 1000)]);

        Assert.Equal([(1, 800), (900, 1000)], merged);
    }

    [Fact]
    public void Missing_names_every_gap_between_the_read_ranges()
    {
        IReadOnlyList<(int First, int Last)> missing = ReadCoverage.Missing([(1, 800), (1201, 1400)], 1, 2568);

        Assert.Equal([(801, 1200), (1401, 2568)], missing);
        Assert.Empty(ReadCoverage.Missing([(1, 2568)], 1, 2568));
        Assert.Equal([(5, 9)], ReadCoverage.Missing([], 5, 9));
    }
}
