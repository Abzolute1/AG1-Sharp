using Windows.Win32;
using Windows.Win32.UI.Shell;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// The owner's screen comes first (the owner, 2026-12-13: "the background UI checks has to stop, it captures screen and kills me in game").
/// The unseen window of these tests is on the owner's own screen: it is activated when it starts and takes the keyboard focus in a
/// test that types, and a game in front loses both. While Windows says a full-screen app, a Direct3D full-screen app or a
/// presentation is in front, no test starts the app: it fails at once, saying why, and is run again when the screen is free.
/// </summary>
internal static class OwnersScreen
{
    /// <summary>The variable that lets the tests start all the same, set to <c>1</c> by someone at the machine who asked for it.</summary>
    public const string AnywayVariable = "AG1S_UITESTS_OVER_FULL_SCREEN";

    /// <summary>Throws when a full-screen app or a presentation is in front, unless <see cref="AnywayVariable"/> is <c>1</c>.</summary>
    /// <exception cref="InvalidOperationException">The owner is in a full-screen app.</exception>
    public static void MustBeFree()
    {
        if (string.Equals(Environment.GetEnvironmentVariable(AnywayVariable), "1", StringComparison.Ordinal))
        {
            return;
        }

        if (UiNative.SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE state).Succeeded
            && state is QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY or QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN or QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
        {
            throw new InvalidOperationException(
                $"A full-screen app is in front on this PC ({state}), so the UI tests do not start the app now: its unseen window would take the focus from it. Run them again when the screen is free.");
        }
    }
}
