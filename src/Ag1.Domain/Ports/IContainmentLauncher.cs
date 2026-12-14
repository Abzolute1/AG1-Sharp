using Ag1.Domain.Containment;

namespace Ag1.Domain.Ports;

/// <summary>
/// Starts executables inside a containment tier (design spec §7.8). This is the only way AG1 Sharp starts a
/// process on the model's behalf.
/// </summary>
public interface IContainmentLauncher
{
    /// <summary>
    /// Starts the process. When this returns, the boundary has been proven by readback and the process is running.
    /// </summary>
    /// <exception cref="Errors.ContainmentException">
    /// The request was refused or the boundary could not be established or verified. No process is left running.
    /// </exception>
    ValueTask<IContainedProcess> LaunchAsync(LaunchRequest request, CancellationToken cancellationToken);
}
