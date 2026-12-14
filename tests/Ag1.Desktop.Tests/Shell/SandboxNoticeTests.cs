using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The sidebar's quiet line about Windows' room for sandboxes (<c>host.status</c>, 2026-12-03): nothing while there is room, a muted line
/// when many have run, a plain sentence when none can start; the background service's own words go to the tooltip.
/// </summary>
public sealed class SandboxNoticeTests
{
    [Fact]
    public void Room_to_spare_or_a_Host_that_does_not_say_shows_nothing()
    {
        Assert.Null(SandboxNotice.Of(null));
        Assert.Null(SandboxNotice.Of(Status(null)));
        Assert.Null(SandboxNotice.Of(Status(new HostSandboxesBody(HostSandboxStates.Ok, 120, 40, 1_800))));
    }

    [Fact]
    public void Many_sandboxes_read_as_a_quiet_line_and_a_full_table_as_a_problem_in_the_services_own_words()
    {
        SandboxNotice many = SandboxNotice.Of(Status(new HostSandboxesBody(HostSandboxStates.Many, 1_900, 600, 1_800, "Many have run.")))!;
        Assert.Equal((false, "Many have run."), (many.IsProblem, many.Detail));
        Assert.StartsWith("You have opened many folders since you signed in to Windows", many.Line, StringComparison.Ordinal);

        SandboxNotice full = SandboxNotice.Of(Status(new HostSandboxesBody(HostSandboxStates.Full, 2_238, 900, 1_800, "No room left.")))!;
        Assert.Equal((true, "No room left."), (full.IsProblem, full.Detail));
        Assert.DoesNotContain("sandbox", full.Line, StringComparison.OrdinalIgnoreCase);
    }

    private static HostStatusBody Status(HostSandboxesBody? sandboxes) => new("test", 1, IpcProtocol.OwnerRole, 1, 1, 0, Offline: true, Sandboxes: sandboxes);
}
