using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Launching;

/// <summary>A process that exists but has not run an instruction: its handles and its id.</summary>
internal sealed class SuspendedProcess : IDisposable
{
    public SuspendedProcess(SafeFileHandle process, SafeFileHandle thread, int pid)
    {
        Process = process;
        Thread = thread;
        Pid = pid;
    }

    /// <summary>The process handle.</summary>
    public SafeFileHandle Process { get; }

    /// <summary>The handle of the suspended initial thread.</summary>
    public SafeFileHandle Thread { get; }

    /// <summary>The process id.</summary>
    public int Pid { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        Thread.Dispose();
        Process.Dispose();
    }
}
