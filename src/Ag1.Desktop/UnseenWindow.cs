using Ag1.Contracts.Ipc;
using Microsoft.UI.Xaml;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop;

/// <summary>
/// A window the UI Automation tests drive without the owner seeing it (the owner's request of 2026-11-22;
/// design notes C26): fully transparent, passing clicks through, out of the taskbar and Alt+Tab, and shown
/// without being activated. It stays on screen, so UI Automation and the captures, which <c>PrintWindow</c> takes from the
/// window's own drawing, work as they do for a window anyone can see.
/// </summary>
/// <remarks>
/// It is honoured only together with an <c>AG1S_DATA_DIR</c> other than the default one, whose pipe is not the user's own
/// Host's: an unseen window can reach only a Host started for it, never the one the user works with.
/// </remarks>
internal static class UnseenWindow
{
    /// <summary>The variable the tests set, to <c>1</c>.</summary>
    public const string Variable = "AG1S_DESKTOP_UNSEEN";

    /// <summary>Whether the window is to be unseen: the variable is <c>1</c> and the data directory is not the default.</summary>
    public static bool Requested(string? dataVariable, string localApplicationData) =>
        string.Equals(Environment.GetEnvironmentVariable(Variable), "1", StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(dataVariable)
        && !string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataVariable)),
            Path.Combine(localApplicationData, HostEnvironment.DefaultDirectoryName),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Shows <paramref name="window"/> transparent, click-through and out of the switchers. It is activated, since a WinUI
    /// window starts its content only then, and the foreground goes straight back to the window that had it.
    /// </summary>
    public static void Show(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.AppWindow.IsShownInSwitchers = false;
        var handle = new HWND(Microsoft.UI.Win32Interop.GetWindowFromWindowId(window.AppWindow.Id));
        nint style = PInvoke.GetWindowLongPtr(handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        _ = PInvoke.SetWindowLongPtr(handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, style | (nint)(WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_TRANSPARENT));
        _ = PInvoke.SetLayeredWindowAttributes(handle, new COLORREF(0), 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        // A supervised dev runner launches its native pane with Windows' hidden
        // startup state. The first ShowWindow call consumes that state; the
        // second gives WebView2 a real, non-activating native surface. The pane
        // remains completely transparent, click-through and absent from task
        // switchers, so this does not expose an interactive desktop window.
        _ = PInvoke.ShowWindow(handle, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        _ = PInvoke.ShowWindow(handle, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        HWND before = PInvoke.GetForegroundWindow();
        window.Activate();
        if (!before.IsNull && before != handle)
        {
            _ = PInvoke.SetForegroundWindow(before);
        }
    }
}
