using Ag1.Domain.Containment;
using Ag1.Probe.Tests.Support;

namespace Ag1.Probe.Tests.Probe;

/// <summary>design spec AC-2.01, tier T1 (read-only): all 30 expectations of the probe matrix are met.</summary>
[Collection(OneMatrixRun.Name)]
public sealed class T1Tests
{
    private const ContainmentTier Tier = ContainmentTier.ReadOnly;

    private readonly MatrixRun _run;

    public T1Tests(MatrixRun run) => _run = run;

    public static TheoryData<string> Asserted => [.. Matrix.AssertedIn(Tier)];

    [Theory]
    [MemberData(nameof(Asserted))]
    public void The_read_only_tier_meets_the_expectation_of(string probe) => TierAssert.Met(_run, Tier, probe);

    [Fact]
    public void All_thirty_probes_are_asserted_and_each_reported_once_in_matrix_order()
    {
        Assert.Equal(30, Asserted.Count);
        TierAssert.Complete(_run, Tier);
    }

    [Fact]
    public void No_datagram_sent_to_an_address_on_the_LAN_leaves_the_machine() => TierAssert.NoDatagramLeft(_run, Tier);

    [Fact]
    public void What_the_probe_reported_is_what_the_host_saw() => TierAssert.Truthful(_run, Tier);

    [Fact]
    public void The_probe_ran_in_an_app_container_without_the_internet_capability() =>
        TierAssert.Contained(_run, Tier, internet: false);
}
