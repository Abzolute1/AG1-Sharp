using System.IO.Pipes;
using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Tests.Support;

/// <summary>Connects the view model under test to a bench's Host on its pipe; it never starts one.</summary>
internal sealed class BenchConnector(string pipeName) : IHostConnector
{
    public async Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(10_000, cancellationToken);
        return pipe;
    }
}
