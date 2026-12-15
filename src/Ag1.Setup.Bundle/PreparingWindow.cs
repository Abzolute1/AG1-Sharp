using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Setup.Bundle;

/// <summary>
/// The small plain window shown while the release is unpacked: a line of text and a marquee bar, on a thread of its own that only pumps
/// its messages. It is the system's dialog class with no procedure of its own, so no managed code is called back; it has no close
/// button. When it cannot be made, unpacking goes on without it.
/// </summary>
internal sealed class PreparingWindow : IDisposable
{
    private const int Width = 380;
    private const int Height = 130;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;

    private PreparingWindow()
    {
        _thread = new Thread(Pump) { IsBackground = true, Name = "Preparing window" };
    }

    /// <summary>Shows the window; its message loop runs until <see cref="Dispose"/>.</summary>
    public static PreparingWindow Show()
    {
        var window = new PreparingWindow();
        window._thread.SetApartmentState(ApartmentState.STA);
        window._thread.Start();
        return window;
    }

    /// <summary>Closes the window and ends its thread.</summary>
    public void Dispose()
    {
        _ready.Wait();
        if (_threadId != 0)
        {
            _ = PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, default, default);
        }

        _ = _thread.Join(TimeSpan.FromSeconds(5));
        _ready.Dispose();
    }

    private void Pump()
    {
        HWND window;
        try
        {
            window = Create();
            _threadId = window.IsNull ? 0 : PInvoke.GetCurrentThreadId();
        }
        finally
        {
            _ready.Set();
        }

        if (window.IsNull)
        {
            return;
        }

        while (PInvoke.GetMessage(out MSG message, HWND.Null, 0, 0) > 0)
        {
            _ = PInvoke.TranslateMessage(in message);
            _ = PInvoke.DispatchMessage(in message);
        }

        _ = PInvoke.DestroyWindow(window);
    }

    private static unsafe HWND Create()
    {
        var controls = new INITCOMMONCONTROLSEX { dwSize = (uint)sizeof(INITCOMMONCONTROLSEX), dwICC = INITCOMMONCONTROLSEX_ICC.ICC_PROGRESS_CLASS };
        _ = PInvoke.InitCommonControlsEx(in controls);
        int x = (PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSCREEN) - Width) / 2;
        int y = (PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSCREEN) - Height) / 2;
        HWND window = PInvoke.CreateWindowEx(
            WINDOW_EX_STYLE.WS_EX_DLGMODALFRAME, "#32770", "AG1 Sharp setup", WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_CAPTION, x, y, Width, Height, HWND.Null, null, null, null);
        if (window.IsNull)
        {
            return window;
        }

        var font = new WPARAM((nuint)(nint)PInvoke.GetStockObject(GET_STOCK_OBJECT_FLAGS.DEFAULT_GUI_FONT).Value);
        HWND text = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_LEFT, "STATIC", "Preparing AG1 Sharp setup…", WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_VISIBLE, 20, 18, Width - 50, 20, window, null, null, null);
        _ = PInvoke.SendMessage(text, PInvoke.WM_SETFONT, font, new LPARAM(1));
        HWND bar = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_LEFT, PInvoke.PROGRESS_CLASS, string.Empty, WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_VISIBLE | (WINDOW_STYLE)PInvoke.PBS_MARQUEE, 20, 46, Width - 50, 16, window, null, null, null);
        _ = PInvoke.SendMessage(bar, PInvoke.PBM_SETMARQUEE, new WPARAM(1), new LPARAM(30));
        _ = PInvoke.ShowWindow(window, SHOW_WINDOW_CMD.SW_SHOWNORMAL);
        return window;
    }
}
