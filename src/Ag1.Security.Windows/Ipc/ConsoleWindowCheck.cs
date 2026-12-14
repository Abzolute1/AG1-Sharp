using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Ag1.Security.Windows.Ipc;

/// <summary>
/// Whether a process has a console with a window (design spec §7.5, revision 19, S-P3-43 and B-P3-03), found
/// out by a helper process that has no console of its own: it attaches to the process's console and asks for the
/// console's window. A console window, also a hidden or minimised one, and a pseudoconsole (Windows Terminal, the
/// gate's runner) have one; a console made without a window does not (measured on 26200: M1 and M2 of
/// design notes). Any failure means no.
/// </summary>
public static class ConsoleWindowCheck
{
    /// <summary>The helper's exit code when the process's console has a window.</summary>
    public const int HasWindow = 0;

    /// <summary>The helper's exit code when the process has a console without a window.</summary>
    public const int NoWindow = 1;

    /// <summary>The helper's exit code when it could not attach to the process's console.</summary>
    public const int NoConsole = 2;

    /// <summary>
    /// The helper's work: ignore Ctrl+C, attach to the console of <paramref name="processId"/>, ask whether it has
    /// a window, detach. Run only in a process started without a console (<see cref="InHelper"/>).
    /// </summary>
    /// <returns><see cref="HasWindow"/>, <see cref="NoWindow"/> or <see cref="NoConsole"/>.</returns>
    public static unsafe int Run(int processId)
    {
        PInvoke.SetConsoleCtrlHandler(null, true);
        if (processId <= 0 || !PInvoke.AttachConsole((uint)processId))
        {
            return NoConsole;
        }

        try
        {
            return PInvoke.GetConsoleWindow() != HWND.Null ? HasWindow : NoWindow;
        }
        finally
        {
            PInvoke.FreeConsole();
        }
    }

    /// <summary>
    /// Starts <paramref name="helper"/> without a console, with <paramref name="arguments"/> and the process id,
    /// and waits at most <paramref name="limit"/> for its answer; a helper still running then is ended.
    /// </summary>
    /// <returns>Whether the helper answered <see cref="HasWindow"/>.</returns>
    public static unsafe bool InHelper(string helper, string arguments, int processId, TimeSpan limit)
    {
        char[] commandLine = [.. $"\"{helper}\" {arguments} {processId}", '\0'];
        STARTUPINFOW startup = default;
        startup.cb = (uint)sizeof(STARTUPINFOW);
        PROCESS_INFORMATION created;
        BOOL started;
        fixed (char* application = helper)
        fixed (char* line = commandLine)
        {
            started = PInvoke.CreateProcess(application, line, null, null, false, PROCESS_CREATION_FLAGS.DETACHED_PROCESS, null, null, &startup, &created);
        }

        if (!started)
        {
            return false;
        }

        PInvoke.CloseHandle(created.hThread);
        using var process = new SafeFileHandle(created.hProcess, ownsHandle: true);
        if (PInvoke.WaitForSingleObject(process, (uint)limit.TotalMilliseconds) != WAIT_EVENT.WAIT_OBJECT_0)
        {
            PInvoke.TerminateProcess(process, 1);
            return false;
        }

        return PInvoke.GetExitCodeProcess(process, out uint code) && code == HasWindow;
    }
}
