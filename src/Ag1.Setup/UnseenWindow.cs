using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Setup;

/// <summary>
/// A sandboxed setup window shown as the desktop's UI tests show theirs (its <c>UnseenWindow</c>): fully transparent, passing clicks
/// through, and the foreground handed straight back, so that taking the pictures disturbs nobody at the machine and no other test's
/// window loses its focus. It stays on screen, so UI Automation and <c>PrintWindow</c>, which reads the window's own drawing, work as
/// for any window. Used only in a sandbox.
/// </summary>
internal static class UnseenWindow
{
    /// <summary>Makes the window <paramref name="handle"/> unseen, then runs <paramref name="activate"/> (a WinUI window starts its content only once activated).</summary>
    public static void Show(nint handle, Action activate)
    {
        ArgumentNullException.ThrowIfNull(activate);
        var window = new HWND(handle);
        int style = PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        _ = PInvoke.SetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, style | (int)(WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_TRANSPARENT));
        _ = PInvoke.SetLayeredWindowAttributes(window, new COLORREF(0), 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        _ = PInvoke.ShowWindow(window, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        HWND before = PInvoke.GetForegroundWindow();
        activate();
        if (!before.IsNull && before != window)
        {
            _ = PInvoke.SetForegroundWindow(before);
        }
    }
}
