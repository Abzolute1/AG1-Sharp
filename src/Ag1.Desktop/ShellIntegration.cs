using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;

namespace Ag1.Desktop;

/// <summary>
/// The desktop in the Windows shell (P6.4 contract 7; plan revisions 93 and 94, design notes C37, C38):
/// its AppUserModelID, its toasts, its tray icon and its jump list, for a window a person can see. The notices come from the shell's rules,
/// which know whether the window is in front and which session it shows; Settings' "Notifications" switches them off.
/// Activating a toast or the tray brings the window to the front, and a toast also opens its session.
/// </summary>
internal sealed class ShellIntegration
{
    /// <summary>The app's name for Windows' grouping of its windows, toasts and taskbar button.</summary>
    public const string AppUserModelId = Presentation.Hosting.DesktopIdentity.Installed;

    private readonly MainWindow _window;
    private readonly Toasts _toasts;
    private readonly TrayIcon _tray;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _jumpList;

    private ShellIntegration(MainWindow window, DisplayPreferences preferences)
    {
        _window = window;
        nint handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        bool installed = SingleInstance.Identity.IsDefault;
        _toasts = new Toasts(session => window.DispatcherQueue.TryEnqueue(() => Open(session)), register: installed);
        _tray = new TrayIcon(handle, TrayWords.Of(window.Shell.Sessions), () => Open(session: null), window.Close);

        Notices notices = window.Shell.Notices;
        notices.Enabled = preferences.Notifications && _toasts.Available;
        notices.Show = notice => window.DispatcherQueue.TryEnqueue(() => _toasts.Show(notice));
        window.Activated += (_, args) => notices.WindowInFront = args.WindowActivationState != WindowActivationState.Deactivated;
        window.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(ShellViewModel.SelectedSession), StringComparison.Ordinal))
            {
                notices.InView = window.Shell.SelectedSession?.SessionId;
            }
        };
        // The jump list follows the sessions at most once every 2 s (C38): a list replaced whole changes it once.
        _jumpList = window.DispatcherQueue.CreateTimer();
        _jumpList.Interval = TimeSpan.FromSeconds(2);
        _jumpList.IsRepeating = false;
        _jumpList.Tick += (_, _) => JumpListWriter.Write(RecentWorkspaces.Of(window.Shell.Sessions));
        window.Shell.Sessions.CollectionChanged += (_, _) =>
        {
            _tray.Show(TrayWords.Of(window.Shell.Sessions));
            if (installed)
            {
                _jumpList.Stop();
                _jumpList.Start();
            }
        };

        // The Settings page's switch is made with the page; it offers notifications only where they can be shown (C37).
        window.NotificationsAvailable = _toasts.Available;
        preferences.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(DisplayPreferences.Notifications), StringComparison.Ordinal))
            {
                notices.Enabled = preferences.Notifications && _toasts.Available;
            }
        };
        window.Closed += (_, _) => End();
    }

    /// <summary>Starts the toasts and the tray for <paramref name="window"/>; both end when it closes, which holds them till then.</summary>
    public static void Start(MainWindow window, DisplayPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(window);
        _ = new ShellIntegration(window, preferences);
    }

    /// <summary>Takes the tray icon away and removes the toasts' registration.</summary>
    private void End()
    {
        _jumpList.Stop();
        _tray.Close();
        _toasts.Close();
    }

    /// <summary>Brings the window to the front and, when one is named and listed, opens that session.</summary>
    private void Open(string? session)
    {
        _window.AppWindow.Show();
        Windows.Win32.PInvoke.SetForegroundWindow(new Windows.Win32.Foundation.HWND(WinRT.Interop.WindowNative.GetWindowHandle(_window)));
        if (session is not null && _window.Shell.Sessions.FirstOrDefault(item => string.Equals(item.SessionId, session, StringComparison.Ordinal)) is { } listed)
        {
            _window.Nav.Open(listed);
        }
    }
}
