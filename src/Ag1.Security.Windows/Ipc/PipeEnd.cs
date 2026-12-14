using System.IO.Pipes;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Ag1.Security.Windows.Ipc;

/// <summary>
/// Whether the client of a server pipe has closed its end, asked of the pipe now (2026-12-11). The Host's reading of a connection
/// learns it only when its pending read completes, a moment after the client's close returned; what the Host says depends on a
/// client being there, such as a preview pane being attached, asks here instead, and is not a moment behind.
/// </summary>
public static class PipeEnd
{
    /// <summary>
    /// True only when the pipe says its client has gone (broken or no longer connected); false while it is there, and when the pipe
    /// cannot say, so that a doubt never takes a client away.
    /// </summary>
    public static unsafe bool ClientClosed(NamedPipeServerStream server)
    {
        ArgumentNullException.ThrowIfNull(server);
        bool held = false;
        Microsoft.Win32.SafeHandles.SafePipeHandle? handle = null;
        try
        {
            handle = server.SafePipeHandle;
            handle.DangerousAddRef(ref held);
            if (PInvoke.PeekNamedPipe(new HANDLE(handle.DangerousGetHandle()), null, 0, null, null, null))
            {
                return false;
            }

            var error = (WIN32_ERROR)Marshal.GetLastPInvokeError();
            return error is WIN32_ERROR.ERROR_BROKEN_PIPE or WIN32_ERROR.ERROR_PIPE_NOT_CONNECTED or WIN32_ERROR.ERROR_NO_DATA;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
        finally
        {
            if (held)
            {
                handle!.DangerousRelease();
            }
        }
    }
}
