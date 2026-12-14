using System.Collections.Specialized;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop;

/// <summary>
/// What a launch asks of the running app (plan revision 94, design notes C38): its own command line
/// once it is connected, and each launch another process hands on. Only <c>--workspace &lt;id&gt;</c> is read: the window comes
/// to the front and opens that workspace's latest session, or the sessions when it has none; an id the Host does not list
/// opens nothing.
/// </summary>
internal sealed class Launches
{
    private readonly MainWindow _window;
    private string? _waiting;

    private Launches(MainWindow window) => _window = window;

    /// <summary>Starts reading launches for <paramref name="window"/>: its own command line, then every one handed on.</summary>
    public static void Start(MainWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var launches = new Launches(window);
        window.Shell.Sessions.CollectionChanged += launches.OnSessions;
        launches.Open(RecentWorkspaces.Requested(Environment.GetCommandLineArgs()), bringForward: false);
        if (SingleInstance.Registered is { } registered)
        {
            registered.Activated += (_, activation) =>
                window.DispatcherQueue.TryEnqueue(() => launches.Open(RecentWorkspaces.Requested(SingleInstance.ArgumentsOf(activation)), bringForward: true));
        }
    }

    private void Open(string? workspace, bool bringForward)
    {
        if (bringForward)
        {
            _window.AppWindow.Show();
            Windows.Win32.PInvoke.SetForegroundWindow(new Windows.Win32.Foundation.HWND(WinRT.Interop.WindowNative.GetWindowHandle(_window)));
        }

        if (workspace is null)
        {
            return;
        }

        if (RecentWorkspaces.LatestSessionOf(_window.Shell.Sessions, workspace) is { } latest)
        {
            _window.Nav.Open(latest);
            _waiting = null;
        }
        else
        {
            // Not listed yet: the sessions arrive once the Host answers, and the workspace is opened then.
            _waiting = _window.Shell.Sessions.Count == 0 ? workspace : null;
        }
    }

    private void OnSessions(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (_waiting is { } workspace && _window.Shell.Sessions.Count > 0)
        {
            _waiting = null;
            Open(workspace, bringForward: false);
        }
    }
}
