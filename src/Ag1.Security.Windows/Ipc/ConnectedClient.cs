using System.IO.Pipes;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace Ag1.Security.Windows.Ipc;

/// <summary>
/// The process at the client end of a pipe, captured when the Host accepted the connection, before it reads a word
/// from it (design spec §7.5, revision 19, S-P3-43). The session comes from the pipe itself, and the Host holds
/// a handle to the process until it has decided, so the process id cannot be given to another process meanwhile.
/// </summary>
public sealed class ConnectedClient : IDisposable
{
    private const int MaxPath = 32_768;

    private readonly SafeFileHandle _process;
    private readonly long _acceptedAt;

    private ConnectedClient(int processId, int sessionId, SafeFileHandle process, long acceptedAt)
    {
        ProcessId = processId;
        SessionId = sessionId;
        _process = process;
        _acceptedAt = acceptedAt;
    }

    /// <summary>The client's process id.</summary>
    public int ProcessId { get; }

    /// <summary>The Windows session of the client, as the pipe reports it (<c>GetNamedPipeClientSessionId</c>).</summary>
    public int SessionId { get; }

    /// <summary>Whether the process still runs.</summary>
    public bool StillRuns => PInvoke.WaitForSingleObject(_process, 0) == WAIT_EVENT.WAIT_TIMEOUT;

    /// <summary>Whether the process was created before the Host accepted the connection.</summary>
    public bool CreatedBeforeConnection =>
        PInvoke.GetProcessTimes(_process, out FILETIME created, out _, out _, out _) && Ticks(created) <= _acceptedAt;

    /// <summary>The full path of the process's image, read from the held handle; null when it cannot be read.</summary>
    public string? ImagePath
    {
        get
        {
            char[] path = new char[MaxPath];
            uint length = MaxPath;
            return PInvoke.QueryFullProcessImageName(_process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, path, ref length)
                ? new string(path, 0, (int)length)
                : null;
        }
    }

    /// <summary>Captures the client of a connected pipe; null when it cannot be identified.</summary>
    public static ConnectedClient? Capture(NamedPipeServerStream server)
    {
        PInvoke.GetSystemTimeAsFileTime(out FILETIME now);
        if (!PInvoke.GetNamedPipeClientProcessId(server.SafePipeHandle, out uint processId)
            || !PInvoke.GetNamedPipeClientSessionId(server.SafePipeHandle, out uint sessionId))
        {
            return null;
        }

        SafeFileHandle process = PInvoke.OpenProcess_SafeHandle(
            PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_ACCESS_RIGHTS.PROCESS_SYNCHRONIZE,
            bInheritHandle: false,
            processId);
        if (process.IsInvalid)
        {
            process.Dispose();
            return null;
        }

        return new ConnectedClient((int)processId, (int)sessionId, process, Ticks(now));
    }

    public void Dispose() => _process.Dispose();

    private static long Ticks(FILETIME time) => ((long)(uint)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;
}
