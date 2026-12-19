using Ag1.Contracts.Model;
using Ag1.Host.Providers;

namespace Ag1.Host.Tests.Providers;

/// <summary>
/// The decision card's request asks a model for the least effort it takes (2026-12-11): the lowest of the levels the catalog lists for it,
/// none at all when it lists none, and low for a profile whose levels the catalog does not know.
/// </summary>
public sealed class OfferEffortTests
{
    [Theory]
    [InlineData(new[] { "low", "medium", "high" }, ModelEffort.Low)]
    [InlineData(new[] { "high", "minimal", "medium" }, ModelEffort.Minimal)]
    [InlineData(new[] { "xhigh", "none", "high" }, ModelEffort.Off)]
    [InlineData(new[] { "max", "xhigh" }, ModelEffort.XHigh)]
    [InlineData(new string[0], ModelEffort.None)]
    public void A_model_the_catalog_wires_is_asked_for_the_lowest_of_its_levels(string[] levels, ModelEffort expected) =>
        Assert.Equal(expected, OfferEffort.Of(wired: true, levels));

    [Fact]
    public void A_profile_whose_levels_are_not_known_is_asked_for_low() =>
        Assert.Equal(ModelEffort.Low, OfferEffort.Of(wired: false, ModelEffortWords.All));
}
