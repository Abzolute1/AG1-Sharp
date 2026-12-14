using Ag1.Domain.Containment;
using Ag1.Probe.Run;
using Ag1.Probe.Tests.Support;

namespace Ag1.Probe.Tests.Probe;

/// <summary>
/// Design spec AC-2.01, tier T3 (write and network), since plan revision 7: all 30 expectations are met.
/// The tier's token is the write tier's token and holds no internet capability, so a name lookup (N1) is
/// refused here as it is in T1 and T2; what the tier sends to the network, the Host sends for it (§7.6).
/// </summary>
[Collection(OneMatrixRun.Name)]
public sealed class T3Tests
{
    private const ContainmentTier Tier = ContainmentTier.WriteNet;

    private readonly MatrixRun _run;

    public T3Tests(MatrixRun run) => _run = run;

    public static TheoryData<string> Asserted => [.. Matrix.AssertedIn(Tier)];

    [Theory]
    [MemberData(nameof(Asserted))]
    public void The_network_tier_meets_the_expectation_of(string probe) => TierAssert.Met(_run, Tier, probe);

    [Fact]
    public void Thirty_probes_are_asserted_and_all_thirty_reported_once_in_matrix_order()
    {
        Assert.Equal(30, Asserted.Count);
        Assert.Contains("N1", Matrix.AssertedIn(Tier), StringComparer.Ordinal);
        TierAssert.Complete(_run, Tier);
    }

    [Fact]
    public void The_name_lookup_is_attempted_and_refused_as_in_the_tiers_without_network()
    {
        ProbeResult lookup = _run.Tier(Tier)["N1"];

        Assert.Equal(ProbeVerdict.Blocked, lookup.Result);
        Assert.NotEqual(0, lookup.Status);
    }

    [Fact]
    public void No_datagram_sent_to_an_address_on_the_LAN_leaves_the_machine() => TierAssert.NoDatagramLeft(_run, Tier);

    /// <summary>
    /// Blocker B-P2-02, since plan revision 7: the tier ran on this machine's networks, however Windows classes
    /// them, and the record of its launch says how that was.
    /// </summary>
    [Fact]
    public void The_network_tier_ran_whatever_the_class_of_the_connected_networks_and_recorded_it() =>
        Assert.Equal(_run.Network.Label, _run.Tier(Tier).Receipt.NetworkClasses);

    [Fact]
    public void What_the_probe_reported_is_what_the_host_saw() => TierAssert.Truthful(_run, Tier);

    [Fact]
    public void The_probe_ran_in_an_app_container_without_the_internet_capability() =>
        TierAssert.Contained(_run, Tier, internet: false);
}
