using System.Globalization;
using System.Runtime.InteropServices;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// A small topmost window on the user's desktop filled with one colour, so that a screen read can be compared with what the
/// screen really shows (audit 2026-12-02, C5). It does not take the focus, is out of the taskbar, lives on a thread of its own
/// that pumps its messages, and is destroyed on that thread when disposed.
/// </summary>
internal sealed partial class PaintedWindow : IDisposable
{
    private const uint Popup = 0x8000_0000;
    private const uint Visible = 0x1000_0000;
    private const uint Topmost = 0x0000_0008;
    private const uint ToolWindow = 0x0000_0080;
    private const uint NoActivate = 0x0800_0000;
    private const uint ShowWithoutActivation = 0x0040 | 0x0010; // SWP_SHOWWINDOW | SWP_NOACTIVATE
    private const uint PaintNow = 0x0001 | 0x0004 | 0x0100; // RDW_INVALIDATE | RDW_ERASE | RDW_UPDATENOW
    private const uint CloseMessage = 0x0010;
    private const uint QuitMessage = 0x0012;

    private static int _classes;

    private readonly Thread _thread;
    private readonly uint _threadId;
    private readonly nint _handle;

    private PaintedWindow(Thread thread, uint threadId, nint handle)
    {
        _thread = thread;
        _threadId = threadId;
        _handle = handle;
    }

    /// <summary>The colour as <c>rrggbb</c>, how the probe prints it.</summary>
    public required string Colour { get; init; }

    /// <summary>The centre of the window on the screen.</summary>
    public required (int X, int Y) Centre { get; init; }

    /// <summary>Shows a window of <paramref name="red"/>, <paramref name="green"/>, <paramref name="blue"/> at (x, y), <paramref name="side"/> pixels square.</summary>
    public static unsafe PaintedWindow Show(byte red, byte green, byte blue, int x = 64, int y = 64, int side = 48)
    {
        using var made = new ManualResetEventSlim();
        nint handle = 0;
        uint threadId = 0;
        bool presented = false;
        string name = string.Create(CultureInfo.InvariantCulture, $"ag1s-painted-{Environment.ProcessId}-{Interlocked.Increment(ref _classes)}");
        var thread = new Thread(() =>
        {
            nint brush = CreateSolidBrush((uint)(red | (green << 8) | (blue << 16)));
            fixed (char* className = name)
            {
                var windowClass = new WindowClass
                {
                    Size = (uint)sizeof(WindowClass),
                    Procedure = GetProcAddress(GetModuleHandleW("user32.dll"), "DefWindowProcW"),
                    Background = brush,
                    ClassName = className,
                };
                _ = RegisterClassExW(in windowClass);
            }

            handle = CreateWindowExW(Topmost | ToolWindow | NoActivate, name, "AG1 Sharp screen check", Popup | Visible, x, y, side, side, 0, 0, 0, 0);
            // A runner may start its children hidden. Explicitly show the test target at the coordinates
            // we give the probe, without activating it or moving any other window, then paint its background.
            presented = handle != 0 && SetWindowPos(handle, -1, x, y, side, side, ShowWithoutActivation)
                && RedrawWindow(handle, 0, 0, PaintNow);
            threadId = GetCurrentThreadId();
            made.Set();
            while (GetMessageW(out Message message, 0, 0, 0) > 0)
            {
                DispatchMessageW(in message);
            }

            DeleteObject(brush);
        })
        { IsBackground = true, Name = "painted window" };
        thread.Start();
        Assert.True(made.Wait(TimeSpan.FromSeconds(10)), "The painted window's thread did not start.");
        if (!presented)
        {
            PostMessageW(handle, CloseMessage, 0, 0);
            PostThreadMessageW(threadId, QuitMessage, 0, 0);
            thread.Join(TimeSpan.FromSeconds(10));
            Assert.Fail("The test window could not be created, shown and painted.");
        }
        return new PaintedWindow(thread, threadId, handle)
        {
            Colour = string.Create(CultureInfo.InvariantCulture, $"{red:x2}{green:x2}{blue:x2}"),
            Centre = (x + (side / 2), y + (side / 2)),
        };
    }

    public string TestState()
    {
        int cloaked = 0;
        int result = DwmGetWindowAttribute(_handle, 14, out cloaked, sizeof(int));
        GetWindowRect(_handle, out Rect bounds);
        nint at = WindowFromPoint(new Point(Centre.X, Centre.Y));
        bool under = at == _handle;
        string kind = at == 0 ? "none" : Class(at);
        return string.Create(CultureInfo.InvariantCulture, $"visible={IsWindowVisible(_handle)} covered={!under} kind={kind} screen={GetSystemMetrics(0)}x{GetSystemMetrics(1)} rect={bounds.Left},{bounds.Top},{bounds.Right},{bounds.Bottom} cloak={cloaked}/{result}");
    }

    private static unsafe string Class(nint window)
    {
        char* buffer = stackalloc char[256];
        string value = new(buffer, 0, Math.Clamp(GetClassNameW(window, buffer, 256), 0, 255));
        string[] names = ["ApplicationFrameWindow", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "Progman", "WorkerW", "Shell_TrayWnd", "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "SysListView32", "Chrome_WidgetWin_1", "TaskManagerWindow", "#32770", "Windows.UI.Composition.DesktopWindowContentBridge", "Windows.UI.Input.InputSite.WindowClass"];
        return names.Contains(value, StringComparer.Ordinal) ? value : "other";
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int GetClassNameW(nint hwnd, char* value, int count);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential)]
    private record struct Point(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint WindowFromPoint(Point point);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Rect rect);

    [LibraryImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DwmGetWindowAttribute(nint window, uint attribute, out int value, int bytes);

    public void Dispose()
    {
        PostMessageW(_handle, CloseMessage, 0, 0);
        PostThreadMessageW(_threadId, QuitMessage, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(10));
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RedrawWindow(nint window, nint rectangle, nint region, uint flags);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint CreateWindowExW(uint extended, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial ushort RegisterClassExW(in WindowClass windowClass);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetModuleHandleW(string module);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetProcAddress(nint module, string name);

    [LibraryImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint CreateSolidBrush(uint colour);

    [LibraryImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetMessageW(out Message message, nint window, uint first, uint last);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint DispatchMessageW(in Message message);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessageW(uint thread, uint message, nuint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetCurrentThreadId();

    /// <summary><c>WNDCLASSEXW</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct WindowClass
    {
        public uint Size;
        public uint Style;
        public nint Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public char* MenuName;
        public char* ClassName;
        public nint SmallIcon;
    }

    /// <summary><c>MSG</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }
}
