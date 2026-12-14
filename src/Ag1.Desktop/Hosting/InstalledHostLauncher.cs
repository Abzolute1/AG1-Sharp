using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace Ag1.Desktop.Hosting;

/// <summary>
/// Starts the Host installed beside the desktop, as <c>ag1s host start</c> does (plan revision 70, C3): always the
/// executable in this app's own directory, never a name looked up; it inherits no handle of this process and belongs to
/// no console, so it outlives the app.
/// </summary>
internal sealed class InstalledHostLauncher : IHostLauncher
{
    private readonly string _hostExecutable = Path.Combine(AppContext.BaseDirectory, HostEnvironment.HostExecutable);

    public unsafe bool Start()
    {
        if (!File.Exists(_hostExecutable))
        {
            return false;
        }

        string quoted = "\"" + _hostExecutable + "\"";
        Span<char> commandLine = stackalloc char[quoted.Length + 1];
        quoted.CopyTo(commandLine);
        commandLine[quoted.Length] = '\0';
        var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW) };
        PROCESS_CREATION_FLAGS flags = PROCESS_CREATION_FLAGS.DETACHED_PROCESS | PROCESS_CREATION_FLAGS.CREATE_NEW_PROCESS_GROUP | PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT;
        bool started = PInvoke.CreateProcess(_hostExecutable, ref commandLine, null, null, bInheritHandles: false, flags, null, Path.GetDirectoryName(_hostExecutable), in startup, out PROCESS_INFORMATION process);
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
