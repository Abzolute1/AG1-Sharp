using Ag1.Domain.Ports;
using Ag1.Domain.Tools;

namespace Ag1.Host.Tests.ToolHosts.Support;

/// <summary>Takes a call's output and keeps none of it.</summary>
internal sealed class DiscardingSink : IToolOutputSink
{
    /// <inheritdoc />
    public ValueTask WriteAsync(ToolOutputChunk chunk, CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
