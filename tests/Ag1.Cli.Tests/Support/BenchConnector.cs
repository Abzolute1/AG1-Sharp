using System.IO.Pipes;
using Ag1.Cli.Hosting;

namespace Ag1.Cli.Tests.Support;

/// <summary>Connects the client under test to the Host of a bench; with no pipe name, there is no Host to find.</summary>
internal sealed class BenchConnector(string? pipeName) : IHostConnector
{
    private readonly List<NamedPipeClientStream> _opened = [];

    /// <summary>Whether the client asked for the Host to be started, each time it connected.</summary>
    public List<bool> StartRequests { get; } = [];

    public async Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken)
    {
        StartRequests.Add(start);
        if (pipeName is null)
        {
            return null;
        }

        _opened.Add(new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous));
        await _opened[^1].ConnectAsync(10_000, cancellationToken);
        return _opened[^1];
    }
}
