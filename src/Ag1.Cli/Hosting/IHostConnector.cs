namespace Ag1.Cli.Hosting;

/// <summary>Finds the Host.</summary>
internal interface IHostConnector
{
    /// <summary>A connected pipe to the Host; null when no Host is running and none was to be started.</summary>
    /// <param name="start">Whether to start the Host when it is not running.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken);
}
