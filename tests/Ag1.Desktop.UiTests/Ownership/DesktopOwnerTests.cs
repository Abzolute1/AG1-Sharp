using Ag1.Desktop.UiTests.Support;
using Ag1.Host.Pipes;

namespace Ag1.Desktop.UiTests.Ownership;

/// <summary>
/// The desktop as an owner client (plan revision 82, design notes C27), with the real app against a real Host
/// whose verifier holds the built <c>ag1s-desktop.exe</c>: an owner when a person can see it, <c>automation</c> when unseen. The
/// rule itself is tested in the Host's <c>DesktopRoleTests</c> and the window check in <c>DesktopWindowCheckTests</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class DesktopOwnerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_app_is_an_owner_when_a_person_can_see_it_and_automation_when_unseen()
    {
        // Seen, it takes the screen for the few seconds the test needs, as the owner rule requires.
        using var verifier = new InstalledClientVerifier(Path.GetDirectoryName(DesktopApp.Executable())!, Environment.ProcessPath!);
        await using DesktopHost host = await DesktopHost.StartAsync(verifier, Ct);
        Assert.True(verifier.HoldsDesktop);

        await using (DesktopApp seen = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: false, Ct))
        {
            await seen.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", Ct);
        }

        await using DesktopApp unseen = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        await unseen.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", automation", StringComparison.Ordinal)), "the automation role", Ct);
    }
}
