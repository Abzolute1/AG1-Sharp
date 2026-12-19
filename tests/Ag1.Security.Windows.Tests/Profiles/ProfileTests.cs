using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Security.Windows.Profiles;
using Ag1.Testing.Containment;

namespace Ag1.Security.Windows.Tests.Profiles;

/// <summary>Capability SID derivation and the AppContainer profile lifecycle (design spec P2.11 step 3).</summary>
public sealed class ProfileTests
{
    private static readonly string[] NetworkCapabilityNames = ["internetClient", "internetClientServer", "privateNetworkClientServer"];

    private static readonly WorkspaceId Workspace = new(0x7e57_0001);
    private static readonly SessionId Session = new(0x7e57_0002);

    [Fact]
    public void A_capability_name_always_derives_the_same_capability_sid()
    {
        string first = CapabilitySids.Derive(CapabilityNames.WorkspaceRead(Workspace));
        string again = CapabilitySids.Derive(CapabilityNames.WorkspaceRead(Workspace));
        string write = CapabilitySids.Derive(CapabilityNames.WorkspaceWrite(Workspace));

        Assert.StartsWith("S-1-15-3-1024-", first, StringComparison.Ordinal);
        Assert.Equal(first, again, StringComparer.Ordinal);
        Assert.NotEqual(first, write, StringComparer.Ordinal);
        Assert.NotEqual(first, CapabilitySids.Derive(CapabilityNames.WorkspaceRead(new WorkspaceId(0x7e57_0003))), StringComparer.Ordinal);
    }

    [Fact]
    public void A_read_only_tier_holds_its_four_capabilities_and_never_the_write_one()
    {
        string write = CapabilitySids.Derive(CapabilityNames.WorkspaceWrite(Workspace));

        IReadOnlyList<string> readOnly = CapabilitySids.ForTier(ContainmentTier.ReadOnly, Workspace, Session);
        IReadOnlyList<string> writing = CapabilitySids.ForTier(ContainmentTier.Write, Workspace, Session);
        IReadOnlyList<string> network = CapabilitySids.ForTier(ContainmentTier.WriteNet, Workspace, Session);
        IReadOnlyList<string> verifier = CapabilitySids.ForTier(ContainmentTier.Write, Workspace, Session, ContainerRole.Verifier);
        string[] shared =
        [
            CapabilitySids.Derive(CapabilityNames.WorkspaceRead(Workspace)),
            CapabilitySids.Derive(CapabilityNames.Toolchain),
            CapabilitySids.Derive(CapabilityNames.Traverse),
        ];

        Assert.Equal(4, readOnly.Count);
        Assert.DoesNotContain(write, readOnly, StringComparer.Ordinal);
        Assert.DoesNotContain(CapabilitySids.InternetClient, readOnly, StringComparer.Ordinal);
        Assert.Equal(shared.Append(Scratch(ContainmentTier.ReadOnly, ContainerRole.Tier)).Order(StringComparer.Ordinal), readOnly, StringComparer.Ordinal);
        Assert.Equal(shared.Append(write).Append(Scratch(ContainmentTier.Write, ContainerRole.Tier)).Order(StringComparer.Ordinal), writing, StringComparer.Ordinal);
        Assert.DoesNotContain(CapabilitySids.InternetClient, writing, StringComparer.Ordinal);

        // Plan revision 7: the network tier's token is the write tier's token but for its own scratch capability (audit
        // 2026-12-02, C2), and so is the verifiers'. No tier holds the internet capability.
        Assert.Equal(shared.Append(write).Append(Scratch(ContainmentTier.WriteNet, ContainerRole.Tier)).Order(StringComparer.Ordinal), network, StringComparer.Ordinal);
        Assert.Equal(shared.Append(write).Append(Scratch(ContainmentTier.Write, ContainerRole.Verifier)).Order(StringComparer.Ordinal), verifier, StringComparer.Ordinal);
        Assert.Equal(4, new[] { readOnly, writing, network, verifier }.SelectMany(static sids => sids).Except(shared.Append(write), StringComparer.Ordinal).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(CapabilitySids.InternetClient, network, StringComparer.Ordinal);
        Assert.All([readOnly, writing, network, verifier], static sids => Assert.Equal(sids.Order(StringComparer.Ordinal), sids, StringComparer.Ordinal));
    }

    private static string Scratch(ContainmentTier tier, ContainerRole role) => CapabilitySids.Derive(CapabilityNames.SessionScratch(Session, tier, role));

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    [InlineData(ContainmentTier.WriteNet)]
    public void No_tier_holds_a_capability_that_opens_or_accepts_a_network_connection(ContainmentTier tier)
    {
        // Plan revision 32 (S-P2-05): without these three Windows lets a container neither connect to nor accept
        // a connection from the network; the launcher grants a token only the planned set.
        Assert.Equal(["S-1-15-3-1", "S-1-15-3-2", "S-1-15-3-3"], CapabilitySids.Network, StringComparer.Ordinal);
        IReadOnlyList<string> sids = CapabilitySids.ForTier(tier, Workspace, Session);
        Assert.Empty(sids.Intersect(CapabilitySids.Network, StringComparer.OrdinalIgnoreCase));

        // Nor the SIDs the operating system derives from the three capabilities' names.
        string[] derived = [.. NetworkCapabilityNames.Select(CapabilitySids.Derive)];
        Assert.Empty(sids.Intersect(derived, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Only_the_first_bad_environment_result_allows_one_more_identical_registration()
    {
        const int BadEnvironment = unchecked((int)0x8007000A);
        const int Denied = unchecked((int)0x80070005);
        const string Name = "ag1s.test";
        var attempts = new List<string>();
        string actual = AppContainerProfile.Ensure(Name, profile =>
        {
            attempts.Add(profile);
            return attempts.Count == 1 ? (BadEnvironment, null) : (0, "test-sid");
        });
        Assert.Equal("test-sid", actual);
        Assert.Equal([Name, Name], attempts, StringComparer.Ordinal);

        attempts.Clear();
        ContainmentException failure = Assert.Throws<ContainmentException>(() => AppContainerProfile.Ensure(Name, profile =>
        {
            attempts.Add(profile);
            return (BadEnvironment, null);
        }));
        Assert.Contains("0x8007000A", failure.Message, StringComparison.Ordinal);
        Assert.Equal([Name, Name], attempts, StringComparer.Ordinal);

        attempts.Clear();
        failure = Assert.Throws<ContainmentException>(() => AppContainerProfile.Ensure(Name, profile =>
        {
            attempts.Add(profile);
            return (Denied, null);
        }));
        Assert.Contains("0x80070005", failure.Message, StringComparison.Ordinal);
        Assert.Equal([Name], attempts, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_profile_is_created_once_found_again_and_deleted_without_a_trace()
    {
        // A name of the tests' second, tiny pool (2026-12-03): a profile alone takes no entry of Windows' table of containers, and
        // the pool keeps even that to four names, apart from the grants' pool. What a holder killed before it deleted left goes first.
        using ContainerLease lease = await ContainerPool.Fresh.LeaseAsync(TestContext.Current.CancellationToken);
        ContainmentMaintenance.DeleteContainers(lease.Stem);
        string name = CapabilityNames.ContainerProfile(lease.Stem, ContainmentTier.ReadOnly, ContainerRole.Tier);
        try
        {
            Assert.False(AppContainerProfile.Exists(name));
            string derived = AppContainerProfile.SidOf(name);

            string created = AppContainerProfile.Ensure(name);
            string again = AppContainerProfile.Ensure(name);

            Assert.StartsWith("S-1-15-2-", created, StringComparison.Ordinal);
            Assert.Equal(derived, created, StringComparer.Ordinal);
            Assert.Equal(created, again, StringComparer.Ordinal);
            Assert.True(AppContainerProfile.Exists(name));
            Assert.Contains(name, AppContainerProfile.RegisteredNames(CapabilityNames.Prefix), StringComparer.Ordinal);
        }
        finally
        {
            AppContainerProfile.Delete(name);
        }

        Assert.False(AppContainerProfile.Exists(name));
        Assert.DoesNotContain(name, AppContainerProfile.RegisteredNames(CapabilityNames.Prefix), StringComparer.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", name)));
        AppContainerProfile.Delete(name);
    }
}
