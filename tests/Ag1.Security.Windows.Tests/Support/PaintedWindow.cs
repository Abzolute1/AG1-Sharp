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
        Assert.True(handle != 0, "The painted window could not be made.");
        return new PaintedWindow(thread, threadId, handle)
        {
            Colour = string.Create(CultureInfo.InvariantCulture, $"{red:x2}{green:x2}{blue:x2}"),
            Centre = (x + (side / 2), y + (side / 2)),
        };
    }

    public void Dispose()
    {
        PostMessageW(_handle, CloseMessage, 0, 0);
        PostThreadMessageW(_threadId, QuitMessage, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(10));
    }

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
