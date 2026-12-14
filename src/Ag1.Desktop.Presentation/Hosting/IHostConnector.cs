namespace Ag1.Desktop.Presentation.Hosting;

/// <summary>Opens a stream to the Host; the desktop's only way to reach it (contract 1).</summary>
public interface IHostConnector
{
    /// <summary>A stream to the Host, or null when none serves the pipe and it was not to be started, or did not start.</summary>
    Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken);
}
