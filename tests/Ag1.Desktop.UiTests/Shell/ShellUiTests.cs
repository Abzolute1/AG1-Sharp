using Ag1.Desktop.UiTests.Support;
using Ag1.Testing.Manifest;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>
/// The shell under UI Automation against a real Host (P6.4 contracts 1 to 3; plan revision 70, C3): the sidebar lists
/// the Host's sessions by their ids, a session the Host makes after launch appears, a selected session shows the Host's
/// own fields, and with no Host the window says so and offers to start one.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ShellUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_a_running_Host_the_sidebar_lists_its_sessions_and_the_header_names_the_Host()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string first = await host.CreateSessionAsync();
        string second = await host.CreateSessionAsync();
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);

        Element firstRow = await app.ElementAsync("sidebar.session." + first, Ct);
        Element secondRow = await app.ElementAsync("sidebar.session." + second, Ct);
        Element status = await app.ElementAsync("shell.host-status", Ct);

        Assert.Equal(UIA_CONTROLTYPE_ID.UIA_ListItemControlTypeId, firstRow.ControlType);
        // v11, stage C: a row is named as a person reads it, its state in words; its full id is its help text (contract 8).
        Assert.Equal($"New session, in {Path.GetFileName(host.WorkspaceOf(first))}, Idle", firstRow.Name[..firstRow.Name.LastIndexOf(", ", StringComparison.Ordinal)]);
        Assert.Equal("Session id " + first, firstRow.HelpText);
        Assert.Equal($"New session, in {Path.GetFileName(host.WorkspaceOf(second))}, Idle", secondRow.Name[..secondRow.Name.LastIndexOf(", ", StringComparison.Ordinal)]);
        Assert.Equal("Session id " + second, secondRow.HelpText);
        // The connection indicator keeps the role accessible even when its details are closed.
        Assert.Equal("Connected: test-host, offline, automation", status.Name);
        status.Invoke();
        Assert.Equal("Connected", (await app.ElementAsync("shell.host-state", Ct)).Name);
        Assert.Contains("offline", (await app.ElementAsync("shell.host-detail", Ct)).Name, StringComparison.Ordinal);
        Assert.Contains("cannot approve", (await app.ElementAsync("shell.host-detail", Ct)).Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_the_Host_creates_after_launch_appears_in_the_list()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.Name, "No sessions yet", StringComparison.Ordinal)), "the empty state", Ct);

        string session = await host.CreateSessionAsync();

        Element row = await app.ElementAsync("sidebar.session." + session, Ct);
        Assert.Equal($"New session, in {Path.GetFileName(host.WorkspaceOf(session))}, Idle", row.Name[..row.Name.LastIndexOf(", ", StringComparison.Ordinal)]);
        Assert.Equal("Session id " + session, row.HelpText);
    }

    [Fact]
    public async Task Selecting_a_session_shows_what_the_Host_reports_about_it()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync();
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);

        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        // The state is in words in the top bar (v11, D5); the id is in the session record, off the primary surfaces.
        Element state = await app.ElementAsync("session.state", Ct);
        Assert.StartsWith("Idle", state.Name, StringComparison.Ordinal);
        (await app.ElementAsync("session.title", Ct)).Invoke();
        (await app.ElementAsync("session.record", Ct)).Invoke();
        Element id = await app.ElementAsync("session.id", Ct);
        Assert.Equal(session, id.Name);
    }

    [Fact]
    public async Task Without_a_Host_the_window_says_so_and_offers_to_start_one_and_to_retry()
    {
        string data = TestManifest.CreateFolder("ag1s-desk-nohost-");
        try
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(data, Ct);

            Element start = await app.ElementAsync("state.start-host", Ct);
            Element retry = await app.ElementAsync("state.retry", Ct);
            Element status = await app.ElementAsync("shell.host-status", Ct);

            Assert.Equal(("Start the background service", "Try to connect again", "Background service not running"), (start.Name, retry.Name, status.Name));
            Assert.True(start.Enabled && retry.Enabled);
        }
        finally
        {
            TestManifest.DeleteFolder(data);
        }
    }
}
