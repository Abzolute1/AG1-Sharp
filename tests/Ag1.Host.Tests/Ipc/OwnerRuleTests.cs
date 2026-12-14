using Ag1.Contracts.Ipc;
using Ag1.Host.Pipes;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The owner role's five conditions (design spec §7.5, revision 19, S-P3-43 and B-P3-03; plan revision 82, C27): each one
/// that fails gives the automation role with its own reason, the ones after it are not asked, and only a client for which all
/// hold is an owner. The last asks <c>ag1s.exe</c> for a console with a window and the desktop for a window a person can see,
/// never the other. Offline is not an input.
/// </summary>
public sealed class OwnerRuleTests
{
    public static TheoryData<int, string?> Failures => new()
    {
        { 0, "the Host could not identify the client's process" },
        { 1, "the client is not the installed ag1s.exe or ag1s-desktop.exe beside the Host" },
        { 2, "the client runs in another Windows session than the Host" },
        { 3, "the client runs in another Windows session than the Host" },
        { 4, "the client's process is not the one that opened the connection" },
        { 5, "the client's console has no window" },
        { 6, null },
    };

    public static TheoryData<int, string?> DesktopFailures => new()
    {
        { 2, "the client runs in another Windows session than the Host" },
        { 4, "the client's process is not the one that opened the connection" },
        { 5, "the desktop has no window a person can see" },
        { 6, null },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void The_first_condition_that_fails_names_itself_and_the_later_ones_are_not_asked(int failing, string? reason)
    {
        var asked = new List<string>();

        RoleDecision decision = OwnerRule.Decide(IpcProtocol.OwnerRole, Evidence(asked, failing, OwnerRule.Client.Cli));

        Assert.Equal(new RoleDecision(reason is null ? IpcProtocol.OwnerRole : IpcProtocol.AutomationRole, reason), decision);
        string[] expected = failing switch
        {
            0 => [],
            1 or 2 or 3 => ["image"],
            4 => ["image", "process"],
            _ => ["image", "process", "console"],
        };
        Assert.Equal(expected, asked, StringComparer.Ordinal);
    }

    [Theory]
    [MemberData(nameof(DesktopFailures))]
    public void The_desktop_is_asked_for_a_window_a_person_can_see_and_never_for_a_console(int failing, string? reason)
    {
        var asked = new List<string>();

        RoleDecision decision = OwnerRule.Decide(IpcProtocol.OwnerRole, Evidence(asked, failing, OwnerRule.Client.Desktop));

        Assert.Equal(new RoleDecision(reason is null ? IpcProtocol.OwnerRole : IpcProtocol.AutomationRole, reason), decision);
        string[] expected = failing switch
        {
            2 => ["image"],
            4 => ["image", "process"],
            _ => ["image", "process", "window"],
        };
        Assert.Equal(expected, asked, StringComparer.Ordinal);
    }

    [Fact]
    public void A_client_that_asks_for_the_automation_role_gets_it_and_nothing_is_asked()
    {
        var asked = new List<string>();
        OwnerRule.Evidence evidence = Evidence(asked, failing: 6, OwnerRule.Client.Desktop);

        Assert.Equal(RoleDecision.Automation, OwnerRule.Decide(IpcProtocol.AutomationRole, evidence));
        Assert.Equal(RoleDecision.Automation, OwnerRule.Decide("host", evidence));
        Assert.Empty(asked);
    }

    /// <summary>Evidence whose condition <paramref name="failing"/> fails, for an image that is <paramref name="client"/>; 6 fails none.</summary>
    private static OwnerRule.Evidence Evidence(List<string> asked, int failing, OwnerRule.Client client) => new(
        Identified: failing != 0,
        InstalledClient: () => Ask(asked, "image", failing == 1 ? OwnerRule.Client.Neither : client),
        ClientSession: failing switch { 2 => 0, 3 => 4, _ => 3 },
        HostSession: 3,
        IsTheConnectedProcess: () => Ask(asked, "process", failing != 4),
        HasConsoleWindow: () => Ask(asked, "console", failing != 5),
        HasSeenWindow: () => Ask(asked, "window", failing != 5));

    private static T Ask<T>(List<string> asked, string what, T answer)
    {
        asked.Add(what);
        return answer;
    }
}
