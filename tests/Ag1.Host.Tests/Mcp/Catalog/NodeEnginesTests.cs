using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.Tests.Mcp.Catalog;

public sealed class NodeEnginesTests
{
    private const string ReaRange = "^22.23.4 || ^24.22.1 || >=26.12.1";

    [Theory]
    [InlineData(">18", "18.20.0", false)]
    [InlineData(">18", "19.0.0", true)]
    [InlineData(">20.1", "20.1.9", false)]
    [InlineData(">20.1", "20.2.0", true)]
    [InlineData(">20.1.0", "20.1.1", true)]
    public void Strict_greater_than_skips_the_whole_partial_version(string range, string version, bool expected) =>
        Assert.Equal(expected, NodeEngines.Satisfies(range, Version.Parse(version), out _));

    [Theory]
    [InlineData("22.17.0", false)]
    [InlineData("22.23.4", true)]
    [InlineData("22.24.0", true)]
    [InlineData("23.0.0", false)]
    [InlineData("24.22.0", false)]
    [InlineData("24.22.1", true)]
    [InlineData("24.24.0", true)]
    [InlineData("25.0.0", false)]
    [InlineData("26.12.0", false)]
    [InlineData("26.12.1", true)]
    public void The_REA_node_engine_range_selects_only_supported_releases(string text, bool expected)
    {
        bool actual = NodeEngines.Satisfies(ReaRange, Version.Parse(text), out string? refusal);

        Assert.Equal(expected, actual);
        Assert.Null(refusal);
    }

    [Theory]
    [InlineData("^22.23.4 || nonsense")]
    [InlineData("22.*.1")]
    [InlineData("22.23.4 - not-a-version")]
    public void A_malformed_node_engine_is_refused(string range)
    {
        Assert.False(NodeEngines.IsValid(range, out string? refusal));
        Assert.Equal("its engines.node range is malformed", refusal);
    }
}
