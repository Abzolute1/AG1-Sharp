using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Security;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Pipes;
using Windows.Win32.System.Threading;

namespace Ag1.Security.Windows.Ipc;

/// <summary>
/// The Host's named pipe (design spec ADR-03): only the current user may open it, clients on other machines
/// are rejected, and the first instance fails if another process already serves the name. A process inside an
/// AppContainer has no entry in the pipe's access list and so cannot open it at all.
/// </summary>
public static class UserPipe
{
    private const uint BufferBytes = 64 * 1024;
    private const int MaxPath = 32_768;

    /// <summary>The current user's security identifier in string form.</summary>
    public static string CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("The current process has no user identity.");
    }

    /// <summary>The logon session this process runs in.</summary>
    public static int CurrentSessionId() => PInvoke.ProcessIdToSessionId(PInvoke.GetCurrentProcessId(), out uint session) ? (int)session : 0;

    /// <summary>Creates one server instance of the pipe <paramref name="name"/>, not yet connected.</summary>
    /// <param name="name">The pipe's name without the <c>\\.\pipe\</c> prefix.</param>
    /// <param name="firstInstance">Whether creation must fail when the name is already served.</param>
    /// <exception cref="IOException">The pipe could not be created; with <paramref name="firstInstance"/>, typically because another Host serves it.</exception>
    public static unsafe NamedPipeServerStream CreateServer(string name, bool firstInstance)
    {
        // A protected access list with one entry: everything for the current user, nothing for anyone else.
        var descriptor = new RawSecurityDescriptor($"D:P(A;;GA;;;{CurrentUserSid()})");
        byte[] binary = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(binary, 0);
        FILE_FLAGS_AND_ATTRIBUTES open = FILE_FLAGS_AND_ATTRIBUTES.PIPE_ACCESS_DUPLEX | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OVERLAPPED;
        if (firstInstance)
        {
            open |= FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_FIRST_PIPE_INSTANCE;
        }

        fixed (byte* pinned = binary)
        {
            var attributes = new SECURITY_ATTRIBUTES { nLength = (uint)sizeof(SECURITY_ATTRIBUTES), lpSecurityDescriptor = pinned, bInheritHandle = false };
            SafeFileHandle handle = PInvoke.CreateNamedPipe(
                @"\\.\pipe\" + name,
                open,
                NAMED_PIPE_MODE.PIPE_TYPE_BYTE | NAMED_PIPE_MODE.PIPE_READMODE_BYTE | NAMED_PIPE_MODE.PIPE_WAIT | NAMED_PIPE_MODE.PIPE_REJECT_REMOTE_CLIENTS,
                PInvoke.PIPE_UNLIMITED_INSTANCES,
                BufferBytes,
                BufferBytes,
                0,
                attributes);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw new IOException($"The pipe '{name}' could not be created (Win32 error {error}).");
            }

            return Wrap(handle);
        }
    }

    /// <summary>The process that opened the client end of a connected pipe; null when it cannot be identified.</summary>
    public static PipeClient? ClientOf(NamedPipeServerStream server)
    {
        if (!PInvoke.GetNamedPipeClientProcessId(server.SafePipeHandle, out uint processId))
        {
            return null;
        }

        using SafeFileHandle process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, bInheritHandle: false, processId);
        if (process.IsInvalid || !PInvoke.ProcessIdToSessionId(processId, out uint session))
        {
            return null;
        }

        char[] path = new char[MaxPath];
        uint length = MaxPath;
        return PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, path, ref length)
            ? new PipeClient((int)processId, new string(path, 0, (int)length), (int)session)
            : null;
    }

    /// <summary>Hands the native handle to a stream, which owns it from here on.</summary>
    private static NamedPipeServerStream Wrap(SafeFileHandle handle)
    {
        SafePipeHandle? pipe = new(handle.DangerousGetHandle(), ownsHandle: true);
        handle.SetHandleAsInvalid();
        handle.Dispose();
        try
        {
            var stream = new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, pipe);
            pipe = null;
            return stream;
        }
        finally
        {
            pipe?.Dispose();
        }
    }
}
