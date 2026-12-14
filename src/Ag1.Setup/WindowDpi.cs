using Windows.Win32;
using Windows.Win32.Foundation;

namespace Ag1.Setup;

/// <summary>The display scale a window is on, before its content has been laid out (the window is sized in physical pixels).</summary>
internal static class WindowDpi
{
    /// <summary>The scale of the window <paramref name="handle"/>: 1 at 96 DPI, 1.5 at 144.</summary>
    public static double ScaleOf(nint handle)
    {
        uint dpi = PInvoke.GetDpiForWindow(new HWND(handle));
        return dpi == 0 ? 1 : dpi / 96.0;
    }
}
