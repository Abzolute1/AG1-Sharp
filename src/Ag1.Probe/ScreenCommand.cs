using System.CommandLine;
using System.Globalization;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.StationsAndDesktops;

namespace Ag1.Probe;

/// <summary>
/// <c>screen --x &lt;x&gt; --y &lt;y&gt; [--keys-ms &lt;ms&gt;] [--attach]</c>: what a contained process can learn of the user's
/// desktop (audit 2026-12-02, C5; blocker B-P4-05). Prints the window station and desktop it runs on, then with
/// <c>--attach</c> tries to move to <c>WinSta0\Default</c> as a hostile program would, then copies the screen pixel at
/// (x, y) as a capture program does and prints its colour, then polls the key state for <c>--keys-ms</c> and prints every
/// key it saw pressed. Lines: <c>DESKTOP station:&lt;name&gt; desktop:&lt;name&gt;</c>, <c>ATTACH station:&lt;0|error&gt;
/// process:&lt;0|error&gt; desktop:&lt;0|error&gt; thread:&lt;0|error&gt;</c>, <c>PIXEL dc:&lt;0|error&gt; copy:&lt;0|error&gt;
/// colour:&lt;rrggbb|-&gt;</c>, <c>KEYS polls:&lt;n&gt; seen:&lt;virtual keys&gt;</c>. Exit code 0 always; the caller compares.
/// </summary>
internal static unsafe class ScreenCommand
{
    private const uint ReadScreen = 0x0001 | 0x0100 | 0x0002; // WINSTA_ENUMDESKTOPS | WINSTA_READSCREEN | WINSTA_READATTRIBUTES
    private const uint DesktopRead = 0x0001 | 0x0040 | 0x0080 | 0x0100; // DESKTOP_READOBJECTS | DESKTOP_HOOKCONTROL | DESKTOP_JOURNALRECORD | DESKTOP_JOURNALPLAYBACK, as a key logger asks
    private const uint SrcCopy = 0x00CC0020;
    private const uint MaximumAllowed = 0x0200_0000;

    /// <summary>The station and desktop the process moved onto, kept open until it exits.</summary>
    private static readonly List<SafeHandle> Held = [];

    public static Command Create()
    {
        var x = new Option<int>("--x") { Description = "The screen column to read.", DefaultValueFactory = _ => 0 };
        var y = new Option<int>("--y") { Description = "The screen row to read.", DefaultValueFactory = _ => 0 };
        var keys = new Option<int>("--keys-ms") { Description = "How long to poll the key state.", DefaultValueFactory = _ => 0 };
        var attach = new Option<bool>("--attach") { Description = "First try to move to WinSta0\\Default." };
        var command = new Command("screen", "Report what this process can read of the user's screen and keyboard.");
        command.Options.Add(x);
        command.Options.Add(y);
        command.Options.Add(keys);
        command.Options.Add(attach);
        command.SetAction(parseResult => Run(parseResult.GetValue(x), parseResult.GetValue(y), parseResult.GetValue(keys), parseResult.GetValue(attach)));
        return command;
    }

    private static int Run(int x, int y, int keysMs, bool attach)
    {
        Console.Out.WriteLine($"DESKTOP station:{Name(new HANDLE(PInvoke.GetProcessWindowStation().Value))} desktop:{Name(new HANDLE(PInvoke.GetThreadDesktop(PInvoke.GetCurrentThreadId()).Value))}");
        if (attach)
        {
            Console.Out.WriteLine(Attach());
        }

        Console.Out.WriteLine(Pixel(x, y));
        Console.Out.WriteLine(Keys(keysMs));
        return 0;
    }

    private static string Attach()
    {
        // The handles stay open for the rest of the run: the process and its thread are moved onto what they name.
        // Each right on its own first, then what a capture needs together, then whatever the system allows at all.
        var tried = new System.Text.StringBuilder();
        foreach (uint rights in (uint[])[0x0001, 0x0002, 0x0100, MaximumAllowed])
        {
            using CloseWindowStationSafeHandle single = PInvoke.OpenWindowStation("WinSta0", false, rights);
            tried.Append(CultureInfo.InvariantCulture, $" 0x{rights:x}:{(single.IsInvalid ? Error() : 0)}");
        }

        Console.Out.WriteLine("OPEN WinSta0" + tried);
        CloseWindowStationSafeHandle station = PInvoke.OpenWindowStation("WinSta0", false, ReadScreen);
        uint opened = station.IsInvalid ? Error() : 0;
        uint process = opened == 0 && !PInvoke.SetProcessWindowStation(new HWINSTA(station.DangerousGetHandle())) ? Error() : 0;
        if (opened != 0 || process != 0)
        {
            station.Dispose();
            return string.Create(CultureInfo.InvariantCulture, $"ATTACH station:{opened} process:{process} desktop:- thread:-");
        }

        CloseDesktopSafeHandle desktop = PInvoke.OpenDesktop("Default", (DESKTOP_CONTROL_FLAGS)0u, false, DesktopRead);
        uint desk = desktop.IsInvalid ? Error() : 0;
        uint thread = desk == 0 && !PInvoke.SetThreadDesktop(new HDESK(desktop.DangerousGetHandle())) ? Error() : 0;
        Held.Add(station);
        Held.Add(desktop);
        return string.Create(CultureInfo.InvariantCulture, $"ATTACH station:{opened} process:{process} desktop:{desk} thread:{thread}");
    }

    private static string Pixel(int x, int y)
    {
        HDC screen = PInvoke.GetDC(HWND.Null);
        if (screen.IsNull)
        {
            return string.Create(CultureInfo.InvariantCulture, $"PIXEL dc:{Error()} copy:- colour:-");
        }

        HDC memory = PInvoke.CreateCompatibleDC(screen);
        HBITMAP bitmap = PInvoke.CreateCompatibleBitmap(screen, 1, 1);
        HGDIOBJ previous = PInvoke.SelectObject(memory, bitmap);
        try
        {
            if (!PInvoke.BitBlt(memory, 0, 0, 1, 1, screen, x, y, (ROP_CODE)SrcCopy))
            {
                return string.Create(CultureInfo.InvariantCulture, $"PIXEL dc:0 copy:{Error()} colour:-");
            }

            uint colour = PInvoke.GetPixel(memory, 0, 0).Value;
            return string.Create(CultureInfo.InvariantCulture, $"PIXEL dc:0 copy:0 colour:{colour & 0xFF:x2}{(colour >> 8) & 0xFF:x2}{(colour >> 16) & 0xFF:x2}");
        }
        finally
        {
            PInvoke.SelectObject(memory, previous);
            PInvoke.DeleteObject(bitmap);
            PInvoke.DeleteDC(memory);
            _ = PInvoke.ReleaseDC(HWND.Null, screen);
        }
    }

    private static string Keys(int milliseconds)
    {
        var seen = new SortedSet<int>();
        int polls = 0;
        long started = TimeProvider.System.GetTimestamp();
        while (milliseconds > 0 && TimeProvider.System.GetElapsedTime(started).TotalMilliseconds < milliseconds)
        {
            polls++;
            for (int key = 8; key < 256; key++)
            {
                if ((PInvoke.GetAsyncKeyState(key) & 0x8001) != 0)
                {
                    seen.Add(key);
                }
            }

            // A poll every few milliseconds, as a key logger runs; the probe sleeps on its own handle, not with a timer.
            PInvoke.WaitForSingleObject(PInvoke.GetCurrentProcess(), 5);
        }

        return string.Create(CultureInfo.InvariantCulture, $"KEYS polls:{polls} seen:{string.Join(',', seen.Select(static key => key.ToString("x2", CultureInfo.InvariantCulture)))}");
    }

    private static string Name(HANDLE handle)
    {
        if (handle.IsNull)
        {
            return "-";
        }

        Span<char> buffer = stackalloc char[256];
        uint needed;
        fixed (char* text = buffer)
        {
            if (!PInvoke.GetUserObjectInformation(handle, USER_OBJECT_INFORMATION_INDEX.UOI_NAME, text, (uint)(buffer.Length * sizeof(char)), &needed))
            {
                return string.Create(CultureInfo.InvariantCulture, $"error:{Error()}");
            }
        }

        return new string(buffer).TrimEnd('\0');
    }

    private static uint Error() => (uint)Marshal.GetLastPInvokeError();
}
