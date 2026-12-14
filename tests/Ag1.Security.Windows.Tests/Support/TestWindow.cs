using System.Runtime.InteropServices;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>
/// A plain Win32 window a test process makes, of the system's <c>STATIC</c> class, to put the desktop's owner condition (plan
/// revision 82, design notes C27) to each kind of window. Each lives on a thread of its own that pumps its
/// messages, so that nothing sent to every window waits on it, and is destroyed on that thread when disposed (a window is
/// destroyed only by the thread that made it). Linked into the Host's and the UI's tests too.
/// </summary>
internal sealed partial class TestWindow : IDisposable
{
    /// <summary><c>WS_VISIBLE</c>.</summary>
    public const uint Visible = 0x1000_0000;

    /// <summary><c>WS_DISABLED</c>.</summary>
    public const uint Disabled = 0x0800_0000;

    /// <summary><c>WS_EX_LAYERED</c>.</summary>
    public const uint Layered = 0x0008_0000;

    /// <summary><c>WS_EX_TRANSPARENT</c>.</summary>
    public const uint ClickThrough = 0x0000_0020;

    private const uint Popup = 0x8000_0000;
    private const uint CloseMessage = 0x0010;
    private const uint QuitMessage = 0x0012;
    private const uint AlphaFlag = 0x2;
    private const uint CloakAttribute = 13;

    private readonly Thread _thread;
    private readonly uint _threadId;

    private TestWindow(Thread thread, uint threadId, nint handle)
    {
        _thread = thread;
        _threadId = threadId;
        Handle = handle;
    }

    /// <summary>The window's handle.</summary>
    public nint Handle { get; }

    /// <summary>Makes a window with <paramref name="style"/> and <paramref name="extended"/>, at <paramref name="x"/>, <paramref name="y"/>, <paramref name="side"/> pixels square.</summary>
    public static TestWindow Create(uint style, uint extended = 0, int x = 120, int y = 120, int side = 160)
    {
        using var made = new ManualResetEventSlim();
        nint handle = 0;
        uint threadId = 0;
        var thread = new Thread(() =>
        {
            handle = CreateWindowExW(extended, "STATIC", "AG1 Sharp owner check", Popup | style, x, y, side, side, 0, 0, 0, 0);
            threadId = GetCurrentThreadId();
            made.Set();
            while (GetMessageW(out Message message, 0, 0, 0) > 0)
            {
                TranslateMessage(in message);
                DispatchMessageW(in message);
            }
        })
        { IsBackground = true, Name = "test window" };
        thread.Start();
        Assert.True(made.Wait(TimeSpan.FromSeconds(10)), "The test window's thread did not start.");
        Assert.True(handle != 0, "The test window could not be made.");
        return new TestWindow(thread, threadId, handle);
    }

    /// <summary>Gives the layered window <paramref name="alpha"/>.</summary>
    public void SetAlpha(byte alpha) => Assert.True(SetLayeredWindowAttributes(Handle, 0, alpha, AlphaFlag));

    /// <summary>Has DWM cloak the window: it stays visible to Windows and is drawn nowhere.</summary>
    public void Cloak()
    {
        int on = 1;
        Assert.Equal(0, DwmSetWindowAttribute(Handle, CloakAttribute, ref on, sizeof(int)));
    }

    public void Dispose()
    {
        PostMessageW(Handle, CloseMessage, 0, 0);
        PostThreadMessageW(_threadId, QuitMessage, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(10));
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint CreateWindowExW(uint extended, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetMessageW(out Message message, nint window, uint first, uint last);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Message message);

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

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);

    [LibraryImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DwmSetWindowAttribute(nint window, uint attribute, ref int value, int size);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetCurrentThreadId();

    /// <summary><c>MSG</c>, as the message loop passes it on.</summary>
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
