using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The operating-system objects of one launch: its job, its pipes and, once created, its suspended process.
/// Disposing it is how a launch fails closed: the job is terminated and every handle closed, so nothing of a
/// launch that did not complete survives it.
/// </summary>
internal sealed class PreparedLaunch : IDisposable
{
    private readonly IProcessNative _native;

    public PreparedLaunch(IProcessNative native)
    {
        _native = native;
        Pipes = new ChildPipes();
        try
        {
            Job = native.CreateJob();
        }
        catch
        {
            Pipes.Dispose();
            throw;
        }
    }

    /// <summary>The job every process of the launch lives in.</summary>
    public SafeFileHandle Job { get; }

    /// <summary>The three pipes; the child's ends are its only inherited handles.</summary>
    public ChildPipes Pipes { get; }

    /// <summary>The process, once it has been created suspended.</summary>
    public SuspendedProcess? Process { get; set; }

    /// <summary>What was proven about the process before it ran.</summary>
    public LaunchReceipt? Receipt { get; set; }

    /// <summary>
    /// Closes the process and the job once every process of the job has ended (design spec §7.8 step 8: the
    /// handles are closed before the exit is journaled). The pipes stay open until the launch is disposed.
    /// </summary>
    public void CloseEnded()
    {
        Process?.Dispose();
        Job.Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (Process is not null && !Job.IsClosed)
            {
                _native.TerminateJob(Job);
            }
        }
        catch (ContainmentException)
        {
            // Closing the job handle below ends its processes too: the job is kill-on-close.
        }
        finally
        {
            Process?.Dispose();
            Job.Dispose();
            Pipes.Dispose();
        }
    }
}
