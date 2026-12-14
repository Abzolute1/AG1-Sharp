using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Ag1.Probe;

/// <summary>
/// Starts a process from inside the container with the plain system call, the way any program there would. A
/// child started like this stays in the probe's job and gets the probe's token, unless containment has a hole.
/// </summary>
internal sealed unsafe class ChildProcess : IDisposable
{
    private readonly SafeFileHandle _process;

    private ChildProcess(SafeFileHandle process, int pid)
    {
        _process = process;
        Pid = pid;
    }

    /// <summary>The child's process id.</summary>
    public int Pid { get; }

    /// <summary>The probe's own executable, for starting a copy of itself.</summary>
    public static string OwnPath => Environment.ProcessPath!;

    /// <summary>Starts <paramref name="commandLine"/>; returns null and the system error when the system refuses.</summary>
    public static ChildProcess? Start(string commandLine, PROCESS_CREATION_FLAGS flags, out int error)
    {
        char[] mutable = [.. commandLine, '\0'];
        STARTUPINFOW startup = default;
        startup.cb = (uint)sizeof(STARTUPINFOW);
        PROCESS_INFORMATION created;
        BOOL ok;
        fixed (char* command = mutable)
        {
            ok = PInvoke.CreateProcess(null, command, null, null, false, flags | PROCESS_CREATION_FLAGS.CREATE_NO_WINDOW, null, null, &startup, &created);
        }

        if (!ok)
        {
            error = Marshal.GetLastPInvokeError();
            return null;
        }

        error = 0;
        PInvoke.CloseHandle(created.hThread);
        return new ChildProcess(new SafeFileHandle((nint)created.hProcess.Value, ownsHandle: true), (int)created.dwProcessId);
    }

    /// <summary>Waits for the child to end and returns its exit code, or null when it is still running.</summary>
    public int? WaitForExit(int milliseconds)
    {
        if (PInvoke.WaitForSingleObject(_process, (uint)milliseconds) != WAIT_EVENT.WAIT_OBJECT_0)
        {
            return null;
        }

        return PInvoke.GetExitCodeProcess(_process, out uint code) ? unchecked((int)code) : null;
    }

    /// <summary>Ends the child.</summary>
    public void Kill() => PInvoke.TerminateProcess(_process, 1);

    /// <inheritdoc />
    public void Dispose() => _process.Dispose();
}
