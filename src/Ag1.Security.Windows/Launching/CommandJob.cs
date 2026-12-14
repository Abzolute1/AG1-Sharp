using Ag1.Domain.Errors;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The job every command a process starts runs in, nested in the job the process itself is in (audit 2026-12-02, C6). It
/// holds what the process's job holds less the tool host's reserve, read back before any command may run in it, so a
/// command, or all of them together, at their limit leave the tool host the memory and the processes it needs to answer
/// the Host. A command that outlives its call (<see cref="ChildCommand.StartInOwnJob"/>) runs in a job of its own nested
/// in this one. One per process; a failure to make it is not kept, so the next command asks again.
/// </summary>
internal static class CommandJob
{
    private static readonly Lock Gate = new();
    private static SafeFileHandle? _shared;

    /// <summary>The job, made on first use.</summary>
    /// <exception cref="ContainmentException">The job could not be made, or its limits did not read back as they were set; no command may start.</exception>
    public static SafeFileHandle Shared
    {
        get
        {
            lock (Gate)
            {
                return _shared ??= Create(OuterLimits());
            }
        }
    }

    /// <summary>
    /// Makes a job with the limits for commands of a process whose own job has <paramref name="outer"/>, and requires them
    /// to read back exactly as they were set.
    /// </summary>
    /// <exception cref="ContainmentException">The job could not be made or its limits read back otherwise.</exception>
    public static SafeFileHandle Create(ExtendedLimits outer)
    {
        ExtendedLimits wanted = ExtendedLimits.ForCommands(outer);
        SafeFileHandle job = JobObjects.Create();
        try
        {
            JobObjects.SetExtendedLimits(job, wanted);
            ExtendedLimits read = JobObjects.QueryExtendedLimits(job);
            return read == wanted
                ? job
                : throw new ContainmentException(ErrorCodes.ContainmentReadbackMismatch, $"The commands' job limits read back as {read}; {wanted} was set.");
        }
        catch
        {
            job.Dispose();
            throw;
        }
    }

    /// <summary>The limits of the job this process is in; none when it is in no job.</summary>
    private static ExtendedLimits OuterLimits()
    {
        using SafeFileHandle self = PInvoke.GetCurrentProcess_SafeHandle();
        using var anyJob = new SafeFileHandle(nint.Zero, ownsHandle: false);
        return PInvoke.IsProcessInJob(self, anyJob, out BOOL inJob) && inJob
            ? JobObjects.QueryExtendedLimits(job: null)
            : new ExtendedLimits(0, 0, 0);
    }
}
