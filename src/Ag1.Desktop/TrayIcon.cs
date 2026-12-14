using System.Drawing;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Desktop;

/// <summary>
/// The tray icon (P6.4 contract 7; plan revision 93, design notes C37), through <c>Shell_NotifyIcon</c>:
/// its tooltip gives the sessions' states in words; a click brings the window to the front; its menu has "Open AG1 Sharp" and
/// "Quit". It lives only while the app runs. Its icon is the app's own, the tesseract, at the small-icon size of the window's
/// display; Windows' own application icon only when that file cannot be read.
/// </summary>
internal sealed unsafe class TrayIcon
{
    private const uint CallbackMessage = 0x8000 + 0x41;
    private const uint OpenCommand = 1;
    private const uint QuitCommand = 2;
    private const uint LeftButtonUp = 0x0202;
    private const uint RightButtonUp = 0x0205;
    private const uint ContextMenu = 0x007B;
    private const nuint SubclassId = 0x4147;

    private readonly HWND _window;
    private readonly Action _open;
    private readonly Action _quit;
    private readonly SUBCLASSPROC _procedure;
    private readonly bool _added;
    private readonly HICON _icon;
    private readonly bool _ownIcon;

    public TrayIcon(nint window, string words, Action open, Action quit)
    {
        _window = new HWND(window);
        _open = open;
        _quit = quit;
        _procedure = Procedure;
        (_icon, _ownIcon) = Icon(_window);
        PInvoke.SetWindowSubclass(_window, _procedure, SubclassId, 0);
        NOTIFYICONDATAW data = Data(NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP, words);
        _added = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, in data);
    }

    /// <summary>Puts <paramref name="words"/> in the tooltip.</summary>
    public void Show(string words)
    {
        if (_added)
        {
            NOTIFYICONDATAW data = Data(NOTIFY_ICON_DATA_FLAGS.NIF_TIP, words);
            PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, in data);
        }
    }

    /// <summary>Takes the icon away; called as the window closes.</summary>
    public void Close()
    {
        if (_added)
        {
            NOTIFYICONDATAW data = Data(default(NOTIFY_ICON_DATA_FLAGS), string.Empty);
            PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, in data);
        }

        PInvoke.RemoveWindowSubclass(_window, _procedure, SubclassId);
        if (_ownIcon)
        {
            PInvoke.DestroyIcon(_icon);
        }
    }

    /// <summary>The app's icon at the small-icon size for the window's display; Windows' application icon when it cannot be read.</summary>
    private static (HICON Icon, bool Own) Icon(HWND window)
    {
        uint dpi = PInvoke.GetDpiForWindow(window);
        int side = PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXSMICON, dpi == 0 ? 96 : dpi);
        HANDLE loaded;
        fixed (char* path = WindowChrome.IconPath)
        {
            loaded = PInvoke.LoadImage(HINSTANCE.Null, path, GDI_IMAGE_TYPE.IMAGE_ICON, side, side, IMAGE_FLAGS.LR_LOADFROMFILE);
        }

        return loaded.IsNull ? (PInvoke.LoadIcon(HINSTANCE.Null, PInvoke.IDI_APPLICATION), false) : (new HICON(loaded.Value), true);
    }

    private NOTIFYICONDATAW Data(NOTIFY_ICON_DATA_FLAGS flags, string words)
    {
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _window,
            uID = 1,
            uFlags = flags,
            uCallbackMessage = CallbackMessage,
            hIcon = _icon,
        };
        data.szTip = words;
        return data;
    }

    private LRESULT Procedure(HWND window, uint message, WPARAM wParam, LPARAM lParam, nuint id, nuint reference)
    {
        if (message != CallbackMessage)
        {
            return PInvoke.DefSubclassProc(window, message, wParam, lParam);
        }

        uint mouse = (uint)(lParam.Value & 0xFFFF);
        if (mouse == LeftButtonUp)
        {
            _open();
        }
        else if (mouse is RightButtonUp or ContextMenu)
        {
            Menu();
        }

        return new LRESULT(0);
    }

    private void Menu()
    {
        using DestroyMenuSafeHandle menu = PInvoke.CreatePopupMenu_SafeHandle();
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, OpenCommand, "Open AG1 Sharp");
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, QuitCommand, "Quit");
        PInvoke.GetCursorPos(out Point point);

        // A tray menu needs its window in front to close when the person clicks elsewhere.
        PInvoke.SetForegroundWindow(_window);
        int chosen = PInvoke.TrackPopupMenuEx(menu, (uint)(TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_NONOTIFY | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON), point.X, point.Y, _window, null);
        PInvoke.PostMessage(_window, 0, default, default);
        if (chosen == OpenCommand)
        {
            _open();
        }
        else if (chosen == QuitCommand)
        {
            _quit();
        }
    }
}
