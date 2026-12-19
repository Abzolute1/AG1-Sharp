using Ag1.Desktop.Presentation.Shell;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Ag1.Desktop;

/// <summary>
/// The desktop's toasts (P6.4 contract 7; plan revision 93, design notes C37), through the Windows App
/// SDK's <c>AppNotificationManager</c>. A toast names a session and what happened; activating it opens that session, and it
/// has no button, so it never answers anything. The registration an unpackaged app's toasts write under the user's
/// registry is removed when the app exits. Where Windows refuses toasts, the desktop goes on without them.
/// </summary>
internal sealed class Toasts
{
    private const string SessionArgument = "session";

    private readonly Action<string?> _open;
    private readonly bool _registered;

    public Toasts(Action<string?> open, bool register)
    {
        _open = open;
        try
        {
            if (register && AppNotificationManager.IsSupported())
            {
                AppNotificationManager.Default.NotificationInvoked += OnInvoked;
                AppNotificationManager.Default.Register();
                _registered = true;
            }
        }
        catch (Exception refused) when (refused is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            _registered = false;
        }
    }

    /// <summary>Whether toasts can be shown on this PC.</summary>
    public bool Available => _registered;

    /// <summary>Shows <paramref name="notice"/>; nothing where toasts are not available.</summary>
    public void Show(Notice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (!_registered)
        {
            return;
        }

        AppNotificationBuilder builder = new AppNotificationBuilder().AddText(notice.Title).AddText(notice.Text);
        if (notice.SessionId is { } session)
        {
            builder.AddArgument(SessionArgument, session);
        }

        try
        {
            AppNotificationManager.Default.Show(builder.BuildNotification());
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // A toast Windows will not show is not worth failing the app for.
        }
    }

    /// <summary>Removes the registration, so that the app leaves nothing in the registry behind it; called as the window closes.</summary>
    public void Close()
    {
        if (!_registered)
        {
            return;
        }

        AppNotificationManager.Default.NotificationInvoked -= OnInvoked;
        try
        {
            AppNotificationManager.Default.UnregisterAll();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Nothing more can be done as the app ends.
        }
    }

    private void OnInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) =>
        _open(args.Arguments.TryGetValue(SessionArgument, out string? session) ? session : null);
}
