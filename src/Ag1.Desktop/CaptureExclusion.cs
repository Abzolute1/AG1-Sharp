using Microsoft.UI.Xaml;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop;

/// <summary>
/// Keeps AG1's own window out of every screen capture when the user turns that on (audit 2026-12-02, C5; blocker B-P4-05).
/// It is off by default: contained processes now run on a window station of their own and were measured unable to copy
/// the screen, so the exclusion adds nothing against them and would cost the owner's own screenshots and recordings. With
/// <c>WDA_EXCLUDEFROMCAPTURE</c> Windows leaves the window out of screen copies, capture APIs and <c>PrintWindow</c> (measured:
/// black), whoever asks. It costs the owner's own screenshots of the window too. The window the UI tests drive unseen is not
/// excluded, since its captures are the tests' evidence and nobody sees it.
/// </summary>
internal static class CaptureExclusion
{
    /// <summary>Excludes <paramref name="window"/> from capture; false when Windows refused, which leaves it as it was.</summary>
    public static bool Apply(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var handle = new HWND(Microsoft.UI.Win32Interop.GetWindowFromWindowId(window.AppWindow.Id));
        return PInvoke.SetWindowDisplayAffinity(handle, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
    }

    /// <summary>
    /// Leaves the window of <paramref name="handle"/> out of capture, or lets capture see it again, at once (Settings → Access); false
    /// when Windows refused, which leaves it as it was.
    /// </summary>
    public static bool Set(nint handle, bool hidden) =>
        PInvoke.SetWindowDisplayAffinity(new HWND(handle), hidden ? WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE : WINDOW_DISPLAY_AFFINITY.WDA_NONE);
}
