using Ag1.Domain.Containment;

namespace Ag1.Domain.Ports;

/// <summary>
/// A running contained process tree and the three pipes that are its only inherited handles. Disposing it
/// terminates the whole tree.
/// </summary>
public interface IContainedProcess : IAsyncDisposable
{
    /// <summary>How the process was started, proven before it ran.</summary>
    LaunchReceipt Receipt { get; }

    /// <summary>The writing end of the child's standard input.</summary>
    Stream StandardInput { get; }

    /// <summary>The reading end of the child's standard output.</summary>
    Stream StandardOutput { get; }

    /// <summary>The reading end of the child's standard error.</summary>
    Stream StandardError { get; }

    /// <summary>
    /// Completes when the root process has exited or the wall-clock limit has passed. In both cases the whole
    /// job has been terminated and its accounting journaled by then.
    /// </summary>
    Task<ContainedExit> Completion { get; }
}
