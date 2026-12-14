using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace Ag1.Cli.Hosting;

/// <summary>
/// Starts the Host for the user. The executable is always the one installed beside this client, never a name
/// that is looked up; it inherits no handle of this process and belongs to no console, so it outlives the
/// command that started it.
/// </summary>
internal static class HostLauncher
{
    public static unsafe bool Start(string hostExecutable)
    {
        if (!File.Exists(hostExecutable))
        {
            return false;
        }

        string quoted = "\"" + hostExecutable + "\"";
        Span<char> commandLine = stackalloc char[quoted.Length + 1];
        quoted.CopyTo(commandLine);
        commandLine[quoted.Length] = '\0';
        var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW) };
        PROCESS_CREATION_FLAGS flags = PROCESS_CREATION_FLAGS.DETACHED_PROCESS | PROCESS_CREATION_FLAGS.CREATE_NEW_PROCESS_GROUP | PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT;
        bool started = PInvoke.CreateProcess(hostExecutable, ref commandLine, null, null, bInheritHandles: false, flags, null, Path.GetDirectoryName(hostExecutable), in startup, out PROCESS_INFORMATION process);
        if (!started)
        {
            _ = Marshal.GetLastPInvokeError();
            return false;
        }

        PInvoke.CloseHandle(process.hThread);
        PInvoke.CloseHandle(process.hProcess);
        return true;
    }
}
