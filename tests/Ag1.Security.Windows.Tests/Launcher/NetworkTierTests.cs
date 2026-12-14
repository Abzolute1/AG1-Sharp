using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal;
using Ag1.Security.Windows.Network;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec SI-05 and §6.3 since revision 7 (blocker B-P2-02): the network tier's token holds no internet
/// capability, so the tier no longer depends on how Windows classes the connected networks. It is admitted on
/// every classification, also with no network and where Windows could not be asked. The classification is
/// still read, once, and recorded with the launch. The other tiers never ask.
/// </summary>
public sealed class NetworkTierTests
{
    public static TheoryData<int, int, int, bool, string> Classifications => new()
    {
        { 1, 0, 0, true, "public" },
        { 1, 1, 0, true, "public+private" },
        { 1, 0, 1, true, "public+domain" },
        { 0, 1, 0, true, "private" },
        { 0, 0, 1, true, "domain" },
        { 0, 2, 1, true, "private+domain" },
        { 0, 0, 0, true, "none" },
        { 0, 1, 0, false, "unknown" },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Classifications))]
    public async Task The_network_tier_is_admitted_on_every_classification_and_records_it(int open, int home, int domain, bool known, string label)
    {
        var networks = new FixedNetworks(new NetworkClasses(open, home, domain, known));
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(networks: networks);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.WriteNet, fixture.NewSession(), "cmd.exe", "/c", "ver"));

        Assert.True(run.Exit.ExitCode == 0, run.Error);
        Assert.Equal(1, networks.Asked);

        // How the networks were classed is in the receipt and in the journal, with the launch.
        Assert.Equal(label, run.Receipt.NetworkClasses);
        Assert.Equal(label, (await LaunchedAsync(fixture, grant)).Network);

        // What makes that safe on every one of them: the token read back holds no internet capability.
        Assert.True(run.Receipt.TokenFacts.IsAppContainer);
        Assert.DoesNotContain(CapabilitySids.InternetClient, run.Receipt.TokenFacts.CapabilitySids, StringComparer.Ordinal);
        Assert.Empty(run.Receipt.TokenFacts.CapabilitySids.Intersect(CapabilitySids.Network, StringComparer.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task The_other_tiers_never_ask_and_record_no_classification(ContainmentTier tier)
    {
        var networks = new FixedNetworks(new NetworkClasses(Public: 1, Private: 0, Domain: 0));
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(networks: networks);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();

        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), "cmd.exe", "/c", "ver"));

        Assert.True(run.Exit.ExitCode == 0, run.Error);
        Assert.Equal(0, networks.Asked);
        Assert.Null(run.Receipt.NetworkClasses);
        Assert.Null((await LaunchedAsync(fixture, grant)).Network);
    }

    [Fact]
    public void The_classification_names_what_is_connected()
    {
        Assert.Equal("public", new NetworkClasses(2, 0, 0).Label);
        Assert.Equal("private", new NetworkClasses(0, 1, 0).Label);
        Assert.Equal("domain", new NetworkClasses(0, 0, 1).Label);
        Assert.Equal("private+domain", new NetworkClasses(0, 1, 1).Label);
        Assert.Equal("public+private+domain", new NetworkClasses(1, 1, 1).Label);
        Assert.Equal("none", new NetworkClasses(0, 0, 0).Label);
        Assert.Equal("unknown", NetworkClasses.Unknown.Label);
    }

    [Fact]
    public void Windows_says_how_it_classes_the_networks_of_this_machine()
    {
        NetworkClasses classes = new Win32NetworkClassifier().Classify();

        // Whatever the answer is on the machine the tests run on, it is an answer, and asking again gives the same.
        Assert.True(classes.Known, "the Network List Manager could not be asked");
        Assert.Equal(classes, new Win32NetworkClassifier().Classify());
    }

    /// <summary>The last launch the journal holds for the workspace.</summary>
    private static async Task<ContainmentLaunched> LaunchedAsync(ContainmentFixture fixture, WorkspaceGrant grant)
    {
        await using JournalReader reader = fixture.Journal.OpenReader();
        IReadOnlyList<JournalEvent> events = await reader.ReadStreamAsync(StreamId.ForWorkspace(grant.WorkspaceId), new StreamVersion(0), JournalReader.MaxPageSize, Ct);
        return events.Select(static stored => EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span)).OfType<ContainmentLaunched>().Last();
    }
}
