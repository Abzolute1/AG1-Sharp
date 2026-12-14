using System.Diagnostics;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>
/// One running app per data directory, and what the jump list's entries start (P6.4 contract 7; plan revision 94,
/// design notes C38): a second launch with the same data directory and <c>--workspace &lt;id&gt;</c> hands its
/// launch to the first and ends, and the first opens that workspace's latest session. The taskbar's jump list itself is
/// outside the app's window and is checked by hand.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class SingleInstanceUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_second_launch_hands_its_workspace_to_the_running_app_and_ends()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string first = await host.CreateSessionAsync();
        string second = await host.CreateSessionAsync();
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + first, Ct)).Select();
        await app.ElementAsync("sidebar.session." + second, Ct);

        var start = new ProcessStartInfo(DesktopApp.Executable(), [Presentation.Shell.RecentWorkspaces.Argument, host.WorkspaceIdOf(second)]) { UseShellExecute = false };
        start.Environment[HostEnvironment.DataDirectoryVariable] = host.Options.DataDirectory;
        start.Environment["AG1S_DESKTOP_UNSEEN"] = "1";
        OwnersScreen.MustBeFree();
        using Process handing = Process.Start(start) ?? throw new InvalidOperationException("The second launch did not start.");
        try
        {
            await handing.WaitForExitAsync(Ct).WaitAsync(TimeSpan.FromSeconds(30), Ct);

            Element row = await app.Uia.UntilAsync(
                () => Element.Find(app.Uia, app.Window, "sidebar.session." + second) is { } found && Selected(found) ? found : null,
                TimeSpan.FromSeconds(30),
                "the second workspace's session selected",
                Ct);
            Assert.Equal(0, handing.ExitCode);
            Assert.True(Selected(row));
        }
        finally
        {
            // A second launch that did not hand on and end would hold the test run's output open: it is ended here.
            if (!handing.HasExited)
            {
                handing.Kill(entireProcessTree: true);
            }
        }
    }

    private static bool Selected(Element row) =>
        ((IUIAutomationSelectionItemPattern)row.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_SelectionItemPatternId)).CurrentIsSelected != 0;
}
