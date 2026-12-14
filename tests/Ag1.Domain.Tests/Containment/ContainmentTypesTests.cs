using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;

namespace Ag1.Domain.Tests.Containment;

/// <summary>The tier defaults, the required job limits and the capability names of design spec §6.3.</summary>
public sealed class ContainmentTypesTests
{
    private const long Gibibyte = 1L << 30;

    private static readonly WorkspaceId Workspace = new(0x1f);
    private static readonly SessionId Session = new(0x2a);
    private static readonly string Stem = CapabilityNames.ContainerStem(0x1f);

    [Fact]
    public void Names_are_derived_from_the_ids_and_never_change()
    {
        Assert.Equal("ag1s.ws.0000000000000000000000000000001f", CapabilityNames.Profile(Workspace));
        Assert.Equal("ag1s.ws.0000000000000000000000000000001f.r", CapabilityNames.WorkspaceRead(Workspace));
        Assert.Equal("ag1s.ws.0000000000000000000000000000001f.w", CapabilityNames.WorkspaceWrite(Workspace));
        Assert.Equal("ag1s.toolchain.r", CapabilityNames.Toolchain);

        // Audit 2026-12-02, C1 and C2: a profile and a scratch capability per container; since 2026-12-03 the profiles are named by a stem.
        Assert.Equal(Stem + ".t1", CapabilityNames.ContainerProfile(Stem, ContainmentTier.ReadOnly, ContainerRole.Tier));
        Assert.Equal(Stem + ".t2", CapabilityNames.ContainerProfile(Stem, ContainmentTier.Write, ContainerRole.Tier));
        Assert.Equal(Stem + ".t3", CapabilityNames.ContainerProfile(Stem, ContainmentTier.WriteNet, ContainerRole.Tier));
        Assert.Equal(Stem + ".vf", CapabilityNames.ContainerProfile(Stem, ContainmentTier.Write, ContainerRole.Verifier));
        Assert.Equal("ag1s.ses.0000000000000000000000000000002a.t1.rw", CapabilityNames.SessionScratch(Session, ContainmentTier.ReadOnly, ContainerRole.Tier));
        Assert.Equal("ag1s.ses.0000000000000000000000000000002a.t2.rw", CapabilityNames.SessionScratch(Session, ContainmentTier.Write, ContainerRole.Tier));
        Assert.Equal("ag1s.ses.0000000000000000000000000000002a.t3.rw", CapabilityNames.SessionScratch(Session, ContainmentTier.WriteNet, ContainerRole.Tier));
        Assert.Equal("ag1s.ses.0000000000000000000000000000002a.vf.rw", CapabilityNames.SessionScratch(Session, ContainmentTier.Write, ContainerRole.Verifier));
        Assert.Equal([Stem + ".t1", Stem + ".t2", Stem + ".t3", Stem + ".vf"], CapabilityNames.ContainerProfiles(Stem));

        // The profiles named by the workspace's id until 2026-12-03 are still deleted with it.
        Assert.Equal(
            ["ag1s.ws.0000000000000000000000000000001f.t1", "ag1s.ws.0000000000000000000000000000001f.t2", "ag1s.ws.0000000000000000000000000000001f.t3", "ag1s.ws.0000000000000000000000000000001f.vf"],
            CapabilityNames.LegacyContainerProfiles(Workspace));
        Assert.Equal(
            [CapabilityNames.Profile(Workspace), .. CapabilityNames.LegacyContainerProfiles(Workspace), .. CapabilityNames.ContainerProfiles(Stem)],
            CapabilityNames.OwnedProfiles(Workspace, Stem));
    }

    [Theory]
    [InlineData("ag1s.ct.0000000000000000000000000000001")]
    [InlineData("ag1s.ct.0000000000000000000000000000001F")]
    [InlineData("ag1s.ws.0000000000000000000000000000001f")]
    [InlineData("ag1s.ct.0000000000000000000000000000001f.t1")]
    [InlineData("")]
    public void A_name_that_is_not_a_container_stem_names_no_container(string stem)
    {
        Assert.False(CapabilityNames.IsContainerStem(stem));
        Assert.Equal(ErrorCodes.LaunchRequestInvalid, Assert.Throws<ContainmentException>(() => CapabilityNames.ContainerProfile(stem, ContainmentTier.ReadOnly, ContainerRole.Tier)).Code);
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly, ContainerRole.Verifier)]
    [InlineData(ContainmentTier.WriteNet, ContainerRole.Verifier)]
    [InlineData(ContainmentTier.HostControl, ContainerRole.Tier)]
    [InlineData(ContainmentTier.None, ContainerRole.Tier)]
    [InlineData(ContainmentTier.Write, (ContainerRole)2)]
    public void A_tier_and_role_without_a_container_have_no_profile_and_no_scratch_capability(ContainmentTier tier, ContainerRole role)
    {
        Assert.Equal(ErrorCodes.LaunchRequestInvalid, Assert.Throws<ContainmentException>(() => CapabilityNames.ContainerProfile(Stem, tier, role)).Code);
        Assert.Equal(ErrorCodes.LaunchRequestInvalid, Assert.Throws<ContainmentException>(() => CapabilityNames.SessionScratch(Session, tier, role)).Code);
    }

    [Fact]
    public void Every_name_fits_the_profile_name_limit_and_carries_the_product_prefix()
    {
        var largestWorkspace = new WorkspaceId(UInt128.MaxValue);
        var largestSession = new SessionId(UInt128.MaxValue);
        string[] names =
        [
            CapabilityNames.Profile(largestWorkspace),
            CapabilityNames.WorkspaceRead(largestWorkspace),
            CapabilityNames.WorkspaceWrite(largestWorkspace),
            CapabilityNames.SessionScratch(largestSession, ContainmentTier.ReadOnly, ContainerRole.Tier),
            CapabilityNames.SessionScratch(largestSession, ContainmentTier.Write, ContainerRole.Tier),
            CapabilityNames.SessionScratch(largestSession, ContainmentTier.WriteNet, ContainerRole.Tier),
            CapabilityNames.SessionScratch(largestSession, ContainmentTier.Write, ContainerRole.Verifier),
            CapabilityNames.Toolchain,
            CapabilityNames.Traverse,
            .. CapabilityNames.ContainerProfiles(CapabilityNames.ContainerStem(UInt128.MaxValue)),
            .. CapabilityNames.LegacyContainerProfiles(largestWorkspace),
        ];

        Assert.Equal(40, CapabilityNames.Profile(largestWorkspace).Length);
        Assert.All(names, static name => Assert.InRange(name.Length, 1, CapabilityNames.MaxProfileNameLength));
        Assert.All(names, static name => Assert.StartsWith(CapabilityNames.Prefix, name, StringComparison.Ordinal));
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void A_read_only_tier_holds_no_write_capability()
    {
        IReadOnlyList<string> readOnly = CapabilityNames.ForTier(ContainmentTier.ReadOnly, Workspace, Session);
        IReadOnlyList<string> write = CapabilityNames.ForTier(ContainmentTier.Write, Workspace, Session);
        IReadOnlyList<string> writeNet = CapabilityNames.ForTier(ContainmentTier.WriteNet, Workspace, Session);

        IReadOnlyList<string> verifier = CapabilityNames.ForTier(ContainmentTier.Write, Workspace, Session, ContainerRole.Verifier);

        // Every tier passes through the folders above its files and reads nothing in them (audit 2026-12-02, W).
        string[] traverse = [CapabilityNames.Traverse];
        Assert.Equal(
            [CapabilityNames.WorkspaceRead(Workspace), CapabilityNames.Toolchain, CapabilityNames.SessionScratch(Session, ContainmentTier.ReadOnly, ContainerRole.Tier), .. traverse],
            readOnly);
        Assert.DoesNotContain(CapabilityNames.WorkspaceWrite(Workspace), readOnly, StringComparer.Ordinal);
        Assert.Equal([CapabilityNames.WorkspaceRead(Workspace), CapabilityNames.WorkspaceWrite(Workspace), CapabilityNames.Toolchain, CapabilityNames.SessionScratch(Session, ContainmentTier.Write, ContainerRole.Tier), .. traverse], write);

        // The network tier and the verifiers hold the write tier's capabilities, each with a scratch capability of its own.
        Assert.Equal([.. write.Take(3), CapabilityNames.SessionScratch(Session, ContainmentTier.WriteNet, ContainerRole.Tier), .. traverse], writeNet);
        Assert.Equal([.. write.Take(3), CapabilityNames.SessionScratch(Session, ContainmentTier.Write, ContainerRole.Verifier), .. traverse], verifier);
    }

    [Theory]
    [InlineData(ContainmentTier.None)]
    [InlineData(ContainmentTier.HostControl)]
    [InlineData((ContainmentTier)9)]
    public void A_tier_without_an_app_container_has_no_capability_names(ContainmentTier tier)
    {
        ContainmentException error = Assert.Throws<ContainmentException>(() => CapabilityNames.ForTier(tier, Workspace, Session));

        Assert.Equal(ErrorCodes.LaunchRequestInvalid, error.Code);
    }

    [Fact]
    public void Each_tier_has_the_default_limits_of_the_plan()
    {
        Assert.Equal(new ResourceCaps(2 * Gibibyte, 64), ResourceCaps.DefaultFor(ContainmentTier.ReadOnly));
        Assert.Equal(new ResourceCaps(4 * Gibibyte, 256), ResourceCaps.DefaultFor(ContainmentTier.Write));
        Assert.Equal(new ResourceCaps(4 * Gibibyte, 256), ResourceCaps.DefaultFor(ContainmentTier.WriteNet));
        Assert.Equal(new ResourceCaps(8 * Gibibyte, 256), ResourceCaps.DefaultFor(ContainmentTier.HostControl));
        Assert.Equal(ErrorCodes.LaunchRequestInvalid, Assert.Throws<ContainmentException>(static () => ResourceCaps.DefaultFor(ContainmentTier.None)).Code);
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(2 * Gibibyte, 64, true)]
    [InlineData((2 * Gibibyte) + 1, 64, false)]
    [InlineData(2 * Gibibyte, 65, false)]
    [InlineData(0, 64, false)]
    [InlineData(2 * Gibibyte, 0, false)]
    [InlineData(-1, 1, false)]
    public void Requested_limits_may_be_tighter_than_the_tier_but_never_looser(long memory, int processes, bool within)
    {
        Assert.Equal(within, new ResourceCaps(memory, processes).IsWithin(ResourceCaps.DefaultFor(ContainmentTier.ReadOnly)));
    }

    [Fact]
    public void Every_job_carries_kill_on_close_both_caps_all_ui_restrictions_and_a_hard_cpu_cap()
    {
        JobLimits limits = JobLimits.For(new ResourceCaps(Gibibyte, 32));

        Assert.Equal(0x2608u, limits.LimitFlags);
        Assert.Equal(Gibibyte, limits.JobMemoryBytes);
        Assert.Equal(32, limits.ActiveProcesses);
        Assert.Equal(0xFFu, limits.UiRestrictions);
        Assert.Equal(0x5u, limits.CpuRateFlags);
        Assert.Equal(9_500, limits.CpuRate);
        Assert.Equal(limits, JobLimits.For(new ResourceCaps(Gibibyte, 32)));
        Assert.NotEqual(limits, limits with { UiRestrictions = 0x7F });
    }

    [Fact]
    public void A_launch_may_ask_for_at_most_twenty_four_hours() =>
        Assert.Equal(86_400_000, LaunchRequest.MaxTimeoutMs);
}
