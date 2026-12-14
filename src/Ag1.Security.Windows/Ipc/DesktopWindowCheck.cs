using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Security.Windows.Ipc;

/// <summary>
/// Whether a process shows a window a person can see (plan revision 82, design notes C27): the desktop's
/// condition for the owner role, where <c>ag1s.exe</c>'s is a console with a window. Windows calls a window visible when no
/// person can see it, so each of these must hold of one top-level window of the process: visible and enabled, not cloaked by
/// DWM, not click-through, not a layered window at alpha 0, and at least <see cref="MinimumSide"/> pixels square of it on a
/// monitor. Any failure to read a fact means no.
/// </summary>
public static class DesktopWindowCheck
{
    /// <summary>The smallest width and height of the part of a window on a monitor.</summary>
    public const int MinimumSide = 32;

    /// <summary>More top-level windows than any session has; the walk stops there.</summary>
    private const int MostWindows = 65_536;

    /// <summary>Whether <paramref name="processId"/> has a top-level window a person can see.</summary>
    public static unsafe bool HasSeenWindow(int processId)
    {
        if (processId <= 0)
        {
            return false;
        }

        HWND window = HWND.Null;
        for (int walked = 0; walked < MostWindows; walked++)
        {
            window = PInvoke.FindWindowEx(HWND.Null, window, null, null);
            if (window.IsNull)
            {
                return false;
            }

            uint owner = 0;
            _ = PInvoke.GetWindowThreadProcessId(window, &owner);
            if (owner == (uint)processId && IsSeen(window))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a person can see the window whose handle is <paramref name="window"/>.</summary>
    public static bool IsSeen(nint window) => IsSeen(new HWND(window));

    private static unsafe bool IsSeen(HWND window)
    {
        if (!PInvoke.IsWindowVisible(window) || !PInvoke.IsWindowEnabled(window))
        {
            return false;
        }

        int* cloaked = stackalloc int[1];
        *cloaked = 1;
        if (PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, cloaked, sizeof(int)).Failed || *cloaked != 0)
        {
            return false;
        }

        var style = (WINDOW_EX_STYLE)(uint)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        if (style.HasFlag(WINDOW_EX_STYLE.WS_EX_TRANSPARENT))
        {
            return false;
        }

        if (style.HasFlag(WINDOW_EX_STYLE.WS_EX_LAYERED))
        {
            byte* alpha = stackalloc byte[1];
            *alpha = 255;
            LAYERED_WINDOW_ATTRIBUTES_FLAGS flags = default;
            if (PInvoke.GetLayeredWindowAttributes(window, null, alpha, &flags) && flags.HasFlag(LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA) && *alpha == 0)
            {
                return false;
            }
        }

        return OnMonitor(window);
    }

    private static bool OnMonitor(HWND window)
    {
        if (!PInvoke.GetWindowRect(window, out RECT bounds))
        {
            return false;
        }

        HMONITOR monitor = PInvoke.MonitorFromWindow(window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (monitor.IsNull || !PInvoke.GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        int width = Math.Min(bounds.right, info.rcMonitor.right) - Math.Max(bounds.left, info.rcMonitor.left);
        int height = Math.Min(bounds.bottom, info.rcMonitor.bottom) - Math.Max(bounds.top, info.rcMonitor.top);
        return width >= MinimumSide && height >= MinimumSide;
    }
}
