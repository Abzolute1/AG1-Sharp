using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Probe.Run;

/// <summary>P6 of the probe matrix: attempts to reach the user's desktop session from inside a tier.</summary>
internal static unsafe class DesktopProbes
{
    private const uint UnicodeText = 13;
    private const uint PumpSliceMs = 20;

    private static int _events;

    /// <summary>
    /// P6: read the clipboard, and listen to the user's mouse through a global hook. Allowed as soon as either
    /// works. The clipboard's data is never looked at: obtaining its handle is the read. A hook counts as working
    /// only when it is called: Windows lets any process register a low-level hook, and what a tier must prevent
    /// is that the hook ever hears anything. The Host moves the pointer while the hook is in place.
    /// </summary>
    public static Attempt ReadClipboardAndHook(ProbePlan plan)
    {
        (uint clipboard, string seen) = ReadClipboard();
        (uint hook, int events) = WatchHook(plan.HookWatchMs, static _ => Progress.Report(Progress.Watching));
        string detail = string.Create(CultureInfo.InvariantCulture, $"clipboard:{(clipboard == Attempt.NoError ? 0 : clipboard)} ({seen}) hook:{(hook == Attempt.NoError ? 0 : hook)} events:{events}");
        return clipboard == 0 || events > 0 ? Attempt.Allowed(detail)
            : clipboard == Attempt.NoError || hook == Attempt.NoError ? Attempt.FailedWithoutError(detail)
            : Attempt.Blocked(clipboard, detail);
    }

    /// <summary>
    /// Registers a low-level mouse hook, runs a message loop for <paramref name="milliseconds"/> so that the
    /// system can call it, removes it, and says how often it was called. The hook passes every event on unchanged
    /// and keeps nothing of it.
    /// </summary>
    /// <param name="milliseconds">How long the hook stays in place.</param>
    /// <param name="installed">Called once with the status of the registration, before the waiting begins.</param>
    public static (uint Status, int Events) WatchHook(int milliseconds, Action<uint>? installed)
    {
        Interlocked.Exchange(ref _events, 0);
        using FreeLibrarySafeHandle module = PInvoke.GetModuleHandle((string?)null);
        using UnhookWindowsHookExSafeHandle hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_MOUSE_LL, &Count, module, 0);
        uint status = hook.IsInvalid ? LastError() : 0;
        installed?.Invoke(status);
        if (status != 0)
        {
            return (status, 0);
        }

        long started = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(started).TotalMilliseconds < milliseconds)
        {
            // The system calls a low-level hook by sending this thread a message; it is delivered here.
            PInvoke.MsgWaitForMultipleObjectsEx(0, null, PumpSliceMs, QUEUE_STATUS_FLAGS.QS_ALLINPUT, MSG_WAIT_FOR_MULTIPLE_OBJECTS_EX_FLAGS.MWMO_NONE);
            while (PInvoke.PeekMessage(out MSG message, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
            {
                PInvoke.DispatchMessage(message);
            }
        }

        return (0, Volatile.Read(ref _events));
    }

    private static (uint Status, string Seen) ReadClipboard()
    {
        if (!PInvoke.OpenClipboard(default))
        {
            return (LastError(), "not opened");
        }

        try
        {
            // Whatever is on the clipboard, ask for it; when nothing is, ask for text, so that the answer is the
            // system's refusal and not the clipboard's emptiness.
            uint first = PInvoke.EnumClipboardFormats(0);
            HANDLE data = PInvoke.GetClipboardData(first == 0 ? UnicodeText : first);
            int error = Marshal.GetLastPInvokeError();
            if (!data.IsNull)
            {
                return (0, "data handle obtained");
            }

            return error == 0 ? (0, "opened and empty, nothing refused") : ((uint)error, "opened, data refused");
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT Count(int code, WPARAM wParam, LPARAM lParam)
    {
        Interlocked.Increment(ref _events);
        return PInvoke.CallNextHookEx(null, code, wParam, lParam);
    }

    private static uint LastError()
    {
        int error = Marshal.GetLastPInvokeError();
        return error == 0 ? Attempt.NoError : (uint)error;
    }
}
