using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Tests.Support;

/// <summary>
/// Test data, labelled so (plan revision 70, C3): a connector that finds no Host, and records whether it was asked to
/// start one. It stands for a machine where nothing serves the pipe.
/// </summary>
internal sealed class FakeNoHostConnector : IHostConnector
{
    public List<bool> StartRequests { get; } = [];

    public Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken)
    {
        StartRequests.Add(start);
        return Task.FromResult<Stream?>(null);
    }
}
