using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// What the containers' window station and desktop guarantee (2026-12-03), read back from Windows without starting a container. The
/// station is the sign-in's shared service station, whose list is not ours, so its clipboard and atoms are closed to contained
/// processes by their job instead; the desktop is ours, and its list admits the containers to no hook, no journal and no switch.
/// </summary>
public sealed class ContainerStationTests
{
    private const int HookControl = 0x0008;
    private const int JournalRecord = 0x0010;
    private const int JournalPlayback = 0x0020;
    private const int SwitchDesktop = 0x0100;
    private const int DesktopRights = 0x0001 | 0x0002 | 0x0004 | 0x0040 | 0x0080 | 0x0002_0000;

    [Fact]
    public void The_desktop_admits_the_system_the_logon_session_and_the_containers_capability_and_no_one_else()
    {
        (RawAcl list, bool isProtected) = ContainerDesktop.ForProcess().DesktopAccess();

        CommonAce[] entries = [.. list.Cast<CommonAce>()];
        string capability = CapabilitySids.Derive(CapabilityNames.Toolchain);
        Assert.True(isProtected, "the desktop's list inherits from the station's");
        Assert.All(entries, static ace => Assert.Equal(AceQualifier.AccessAllowed, ace.AceQualifier));
        Assert.Equal(3, entries.Length);
        Assert.Contains(entries, static ace => ace.SecurityIdentifier == new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
        Assert.Contains(entries, static ace => ace.SecurityIdentifier.Value.StartsWith("S-1-5-5-", StringComparison.Ordinal));
        CommonAce containers = Assert.Single(entries, ace => string.Equals(ace.SecurityIdentifier.Value, capability, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(DesktopRights, containers.AccessMask);
        Assert.Equal(0, containers.AccessMask & (HookControl | JournalRecord | JournalPlayback | SwitchDesktop));

        // Nothing generic: neither every application package nor every restricted one, nor everyone.
        Assert.DoesNotContain(entries, static ace => ace.SecurityIdentifier.Value is "S-1-15-2-1" or "S-1-15-2-2" or "S-1-1-0");
    }

    [Fact]
    public void The_station_is_the_sign_ins_shared_service_station_and_its_list_is_read_as_it_is()
    {
        ContainerDesktop desktop = ContainerDesktop.ForProcess();

        // Told as it is, not as we would have it: the station's list is whoever created it first in this sign-in.
        Assert.Matches(@"^Service-0x[0-9a-f]+-[0-9a-f]+\$\\ag1s-\d+$", desktop.Name);
        (RawAcl list, _) = desktop.StationAccess();
        Assert.True(list.Count > 0);
    }

    [Fact]
    public void Every_contained_job_closes_the_shared_stations_clipboard_and_atoms_and_other_jobs_windows()
    {
        const uint Handles = 0x0001, ReadClipboard = 0x0002, WriteClipboard = 0x0004, GlobalAtoms = 0x0020;

        JobLimits limits = JobLimits.For(ResourceCaps.DefaultFor(ContainmentTier.WriteNet));

        Assert.Equal(Handles | ReadClipboard | WriteClipboard | GlobalAtoms, limits.UiRestrictions & (Handles | ReadClipboard | WriteClipboard | GlobalAtoms));
        Assert.Equal(JobLimits.AllUiRestrictions, limits.UiRestrictions);
    }
}
